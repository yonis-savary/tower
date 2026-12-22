using App.Domain.Events;
using App.Domain.Histories;
using App.Domain.Tasks.Notes;
using App.Models;
using Cube.Data;
using Cube.Data.Sql;

namespace App.Domain.Tasks;

public sealed class TaskService(Database database, HistoryService history, EventAnnouncer announcer)
{
    public const string StatusTodo = "todo";
    public const string StatusDone = "done";
    public const string StatusCancelled = "cancelled";

    public static readonly IReadOnlyList<string> Statuses =
        [StatusTodo, "in_progress", "in_review", "finalizing", StatusDone, StatusCancelled];

    public const string SprintPlanned = "planned";
    public const string SprintActive = "active";
    public const string SprintClosed = "closed";

    public static readonly IReadOnlyList<string> TaskRelations = ["_jira_issue"];

    public static readonly IReadOnlyList<string> SprintRelations = ["links", "docPages._page", "diagrams._diagram"];

    sealed record Announcement(History Line, IReadOnlyDictionary<string, object?> Payload);


    public Task<Bunch<TaskModel>> ListTasks(long workspace) =>
        TaskModel.Select(TaskRelations)
            .Where("workspace", workspace)
            .Order("position", "ASC")
            .Order("id", "ASC")
            .ToBunchAsync();


    public async Task<TaskModel?> FindTask(long workspace, long id) =>
        await TaskModel.FindAsync(id) is { } task && task.Workspace == workspace ? task : null;


    // null when the sprint cannot receive tasks
    public async Task<TaskModel?> CreateTask(
        long workspace,
        long user,
        string title,
        string description,
        long? sprint,
        long? jiraIssue = null,
        string? link = null)
    {
        if (!await AcceptsTasks(workspace, sprint))
            return null;

        var task = await NewTask(
                workspace,
                sprint,
                title,
                description,
                await NextPosition(workspace, sprint),
                jiraIssue,
                link)
            .SaveAsync();
        await Announce(await Log(task, "task.created", user));

        return task;
    }


    // null when the sprint cannot receive tasks
    public async Task<IReadOnlyList<TaskModel>?> CreateTasks(
        long workspace,
        long user,
        IReadOnlyList<NoteTask> notes,
        long? sprint)
    {
        if (!await AcceptsTasks(workspace, sprint))
            return null;

        var (tasks, announcements) = await database.TransactionAsync(async _ =>
        {
            var tasks = new List<TaskModel>();
            var announcements = new List<Announcement>();
            var position = await NextPosition(workspace, sprint);

            foreach (var note in notes)
            {
                var task = await NewTask(workspace, sprint, note.Title, note.Description, position++).SaveAsync();
                tasks.Add(task);
                announcements.Add(await Log(task, "task.created", user));
            }

            return (tasks, announcements);
        });

        // Only once committed: the devices channel writes the deliveries against these history lines
        foreach (var announcement in announcements)
            await Announce(announcement);

        return tasks;
    }


    public async Task<TaskModel> UpdateTask(TaskModel task, long user, string title, string description, string? link)
    {
        if (task.Title == title && task.Description == description && task.Link == link)
            return task;

        var previous = task.Title;
        task.Title = title;
        task.Description = description;
        task.Link = link;
        task.UpdatedAt = DateTime.UtcNow;
        await task.SaveAsync();

        await Announce(
            await Log(task, "task.updated", user, new Dictionary<string, object?> { ["previous_title"] = previous }));

        return task;
    }


    // `ordered` lists the tasks of the destination list in their new order, null keeps the positions.
    // null when the sprint cannot receive tasks, or a listed task is not in this workspace
    public async Task<TaskModel?> MoveTask(
        TaskModel task,
        long user,
        long? sprint,
        string status,
        IReadOnlyList<long>? ordered)
    {
        var sprintChanged = task.Sprint != sprint;
        if (sprintChanged && !await AcceptsTasks(task.Workspace, sprint))
            return null;

        var order = ordered?.Distinct().ToList();
        IReadOnlyList<TaskModel> neighbours = [];
        if (order is not null)
        {
            if (!order.Contains(task.Id))
                return null;

            neighbours = await TaskModel.Select()
                .Where("workspace", task.Workspace)
                .WhereIn("id", order)
                .FetchAsync();
            if (neighbours.Count != order.Count)
                return null;
        }

        var announcements = await database.TransactionAsync(async _ =>
        {
            var announcements = new List<Announcement>();
            var previousStatus = task.Status;
            var previousSprint = task.Sprint;
            var statusChanged = previousStatus != status;
            var now = DateTime.UtcNow;

            task.Status = status;
            task.Sprint = sprint;
            if (statusChanged || sprintChanged)
                task.UpdatedAt = now;
            if (statusChanged)
                task.DoneAt = status == StatusDone ? now : null;
            if (sprintChanged && order is null)
                task.Position = await NextPosition(task.Workspace, sprint);

            foreach (var neighbour in neighbours)
                await Reposition(task, neighbour, order!.IndexOf(neighbour.Id));

            await task.SaveAsync();

            if (statusChanged)
                announcements.Add(
                    await Log(
                        task,
                        "task.status_changed",
                        user,
                        new Dictionary<string, object?>
                        {
                            ["from"] = previousStatus,
                            ["to"] = status,
                        }));
            if (sprintChanged)
                announcements.Add(
                    await Log(
                        task,
                        "task.sprint_changed",
                        user,
                        new Dictionary<string, object?>
                        {
                            ["from"] = await SprintName(previousSprint),
                            ["to"] = await SprintName(sprint),
                        }));

            return announcements;
        });

        // Only once committed: the devices channel writes the deliveries against these history lines
        foreach (var announcement in announcements)
            await Announce(announcement);

        return task;
    }


    // Newest first, with their author
    public Task<Bunch<History>> HistoryOf(TaskModel task) =>
        History.Select("_user")
            .Where("task", task.Id)
            .Order("id", "DESC")
            .ToBunchAsync();


    // Oldest first
    public Task<Bunch<Sprint>> ListSprints(long workspace) =>
        Sprint.Select(SprintRelations)
            .Where("workspace", workspace)
            .Order("id", "ASC")
            .ToBunchAsync();


    public async Task<Sprint?> SoleActiveSprint(long workspace)
    {
        var active = await Sprint.Select()
            .Where("workspace", workspace)
            .Where("state", SprintActive)
            .WithLimit(2)
            .FetchAsync();

        return active.Count == 1 ? active[0] : null;
    }


    public async Task<Sprint?> FindSprint(long workspace, long id) =>
        await Sprint.FindAsync(id) is { } sprint && sprint.Workspace == workspace ? sprint : null;


    public async Task<Sprint> CreateSprint(long workspace, long user, string name)
    {
        var sprint = await new Sprint
        {
            Workspace = workspace,
            Name = name,
            State = SprintPlanned,
            CreatedAt = DateTime.UtcNow,
        }.SaveAsync();

        await AnnounceSprint(sprint, "sprint.created", user);

        return sprint;
    }


    public async Task OpenSprint(Sprint sprint, long user)
    {
        if (sprint.State == SprintActive)
            return;

        sprint.State = SprintActive;
        sprint.OpenedAt = DateTime.UtcNow;
        sprint.ClosedAt = null;
        await sprint.SaveAsync();

        await AnnounceSprint(sprint, "sprint.opened", user);
    }


    // Only marks the sprint as finished: its tasks stay where they are. false when the sprint is not active
    public async Task<bool> CloseSprint(Sprint sprint, long user)
    {
        if (sprint.State != SprintActive)
            return false;

        sprint.State = SprintClosed;
        sprint.ClosedAt = DateTime.UtcNow;
        await sprint.SaveAsync();

        await AnnounceSprint(sprint, "sprint.closed", user);

        return true;
    }


    public async Task<SprintLink?> FindLink(long workspace, long id) =>
        await SprintLink.FindAsync(id) is { } link && await FindSprint(workspace, link.Sprint) is not null
            ? link
            : null;


    // null when the sprint is closed
    public async Task<SprintLink?> AddLink(Sprint sprint, long user, string url, string? label)
    {
        if (sprint.State == SprintClosed)
            return null;

        var link = await new SprintLink
        {
            Sprint = sprint.Id,
            Url = url,
            Label = label,
            CreatedAt = DateTime.UtcNow,
        }.SaveAsync();

        await AnnounceSprint(
            sprint,
            "sprint.link_added",
            user,
            new Dictionary<string, object?> { ["link"] = label ?? url });

        return link;
    }


    // false when the sprint is closed
    public async Task<bool> UpdateLink(SprintLink link, long user, string url, string? label)
    {
        var sprint = (await Sprint.FindAsync(link.Sprint))!;
        if (sprint.State == SprintClosed)
            return false;

        link.Url = url;
        link.Label = label;
        await link.SaveAsync();

        await AnnounceSprint(
            sprint,
            "sprint.link_updated",
            user,
            new Dictionary<string, object?> { ["link"] = label ?? url });

        return true;
    }


    // false when the sprint is closed
    public async Task<bool> RemoveLink(SprintLink link, long user)
    {
        var sprint = (await Sprint.FindAsync(link.Sprint))!;
        if (sprint.State == SprintClosed)
            return false;

        await SprintLink.DeleteIdAsync(link.Id);

        await AnnounceSprint(
            sprint,
            "sprint.link_removed",
            user,
            new Dictionary<string, object?> { ["link"] = link.Label ?? link.Url });

        return true;
    }


    public async Task<SprintDocPage?> FindDocPageLink(long workspace, long id) =>
        await SprintDocPage.FindAsync(id) is { } link && await FindSprint(workspace, link.Sprint) is not null
            ? link
            : null;


    // A page already linked to the sprint is answered as is. null when the sprint is closed
    public async Task<SprintDocPage?> AddDocPage(Sprint sprint, long user, DocPage page)
    {
        if (sprint.State == SprintClosed)
            return null;

        var existing = await SprintDocPage.Select()
            .Where("sprint", sprint.Id)
            .Where("page", page.Id)
            .FirstAsync();
        if (existing is not null)
            return existing;

        var link = await new SprintDocPage
        {
            Sprint = sprint.Id,
            Page = page.Id,
            CreatedAt = DateTime.UtcNow,
        }.SaveAsync();

        await AnnounceSprint(
            sprint,
            "sprint.doc_page_added",
            user,
            new Dictionary<string, object?> { ["page"] = page.Title });

        return link;
    }


    // false when the sprint is closed
    public async Task<bool> RemoveDocPage(SprintDocPage link, long user)
    {
        var sprint = (await Sprint.FindAsync(link.Sprint))!;
        if (sprint.State == SprintClosed)
            return false;

        var title = (await DocPage.FindAsync(link.Page))!.Title;
        await SprintDocPage.DeleteIdAsync(link.Id);

        await AnnounceSprint(
            sprint,
            "sprint.doc_page_removed",
            user,
            new Dictionary<string, object?> { ["page"] = title });

        return true;
    }


    public async Task<SprintDiagram?> FindDiagramLink(long workspace, long id) =>
        await SprintDiagram.FindAsync(id) is { } link && await FindSprint(workspace, link.Sprint) is not null
            ? link
            : null;


    // A diagram already linked to the sprint is answered as is. null when the sprint is closed
    public async Task<SprintDiagram?> AddDiagram(Sprint sprint, long user, Diagram diagram)
    {
        if (sprint.State == SprintClosed)
            return null;

        var existing = await SprintDiagram.Select()
            .Where("sprint", sprint.Id)
            .Where("diagram", diagram.Id)
            .FirstAsync();
        if (existing is not null)
            return existing;

        var link = await new SprintDiagram
        {
            Sprint = sprint.Id,
            Diagram = diagram.Id,
            CreatedAt = DateTime.UtcNow,
        }.SaveAsync();

        await AnnounceSprint(
            sprint,
            "sprint.diagram_added",
            user,
            new Dictionary<string, object?> { ["diagram"] = diagram.Title });

        return link;
    }


    // false when the sprint is closed
    public async Task<bool> RemoveDiagram(SprintDiagram link, long user)
    {
        var sprint = (await Sprint.FindAsync(link.Sprint))!;
        if (sprint.State == SprintClosed)
            return false;

        var title = (await Diagram.FindAsync(link.Diagram))!.Title;
        await SprintDiagram.DeleteIdAsync(link.Id);

        await AnnounceSprint(
            sprint,
            "sprint.diagram_removed",
            user,
            new Dictionary<string, object?> { ["diagram"] = title });

        return true;
    }


    static TaskModel NewTask(
        long workspace,
        long? sprint,
        string title,
        string description,
        long position,
        long? jiraIssue = null,
        string? link = null)
    {
        var now = DateTime.UtcNow;
        return new TaskModel
        {
            Workspace = workspace,
            Sprint = sprint,
            Title = title,
            Description = description,
            Status = StatusTodo,
            Position = position,
            JiraIssue = jiraIssue,
            Link = link,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }


    static async Task Reposition(TaskModel moved, TaskModel neighbour, long position)
    {
        if (neighbour.Id == moved.Id)
        {
            moved.Position = position;
            return;
        }

        if (neighbour.Position == position)
            return;

        neighbour.Position = position;
        await neighbour.SaveAsync();
    }


    async Task<bool> AcceptsTasks(long workspace, long? sprint)
    {
        if (sprint is null)
            return true;

        return await FindSprint(workspace, sprint.Value) is { State: not SprintClosed };
    }


    static async Task<long> NextPosition(long workspace, long? sprint)
    {
        var last = await TaskModel.Select()
            .Where("workspace", workspace)
            .Where("sprint", sprint)
            .Order("position", "DESC")
            .FirstAsync();

        return last is null ? 0 : last.Position + 1;
    }


    static async Task<string?> SprintName(long? sprint) =>
        sprint is null ? null : (await Sprint.FindAsync(sprint.Value))?.Name;


    async Task<Announcement> Log(
        TaskModel task,
        string type,
        long user,
        IReadOnlyDictionary<string, object?>? details = null)
    {
        var written = new Dictionary<string, object?> { ["title"] = task.Title };
        var payload = new Dictionary<string, object?>
        {
            ["task"] = task.Id,
            ["title"] = task.Title,
            ["status"] = task.Status,
            ["sprint"] = task.Sprint,
        };
        foreach (var (key, value) in details ?? new Dictionary<string, object?>())
        {
            written[key] = value;
            payload[key] = value;
        }

        var line = await history.Log(task.Workspace, type, written, user: user, task: task.Id);
        return new Announcement(line, payload);
    }


    async Task AnnounceSprint(
        Sprint sprint,
        string type,
        long user,
        IReadOnlyDictionary<string, object?>? details = null)
    {
        var written = new Dictionary<string, object?> { ["name"] = sprint.Name };
        var payload = new Dictionary<string, object?>
        {
            ["sprint"] = sprint.Id,
            ["name"] = sprint.Name,
        };
        foreach (var (key, value) in details ?? new Dictionary<string, object?>())
        {
            written[key] = value;
            payload[key] = value;
        }

        await Announce(new Announcement(await history.Log(sprint.Workspace, type, written, user: user), payload));
    }


    Task Announce(Announcement announcement) => announcer.Announce(announcement.Line, announcement.Payload);
}
