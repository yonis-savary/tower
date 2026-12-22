using System.Text.Json;
using App.Models;

namespace App.Domain.Tasks;

// History is kept 31 days: before, a task only has its creation and its completion to place it
public sealed class TaskTimelineService
{
    const string StatusChanged = "task.status_changed";

    static readonly Dictionary<string, string> Categories = new()
    {
        [TaskService.StatusTodo] = TimelineSpan.Todo,
        [TaskService.StatusDone] = TimelineSpan.Done,
        [TaskService.StatusCancelled] = TimelineSpan.Done,
    };


    // [start, end[ in UTC; oldest start first
    public async Task<IReadOnlyList<object>> Timeline(long workspace, DateTime start, DateTime end)
    {
        var changes = await StatusChanges(workspace);
        var tasks = await TaskModel.Select("_sprint")
            .Where("workspace", workspace)
            .FetchAsync();

        return
        [
            .. tasks
                .Select(task => (task, span: Place(task, changes.GetValueOrDefault(task.Id, []), start, end)))
                .Where(entry => entry.span is not null)
                .OrderBy(entry => entry.span!.StartedAt ?? entry.span.CreatedAt)
                .ThenBy(entry => entry.task.Id)
                .Select(entry => Entry(entry.task, entry.span!))
        ];
    }


    public static string CategoryOf(string? status) =>
        status is not null && Categories.TryGetValue(status, out var category) ? category : TimelineSpan.InProgress;


    static TimelineSpan? Place(TaskModel task, IReadOnlyList<StatusChange> changes, DateTime start, DateTime end)
    {
        var ended = task.Status == TaskService.StatusCancelled ? task.UpdatedAt : task.DoneAt;
        return TimelineSpan.Place(changes, CategoryOf(task.Status), task.CreatedAt, ended, start, end);
    }


    static object Entry(TaskModel task, TimelineSpan span) =>
        new
        {
            id = task.Id,
            title = task.Title,
            status = task.Status,
            status_category = CategoryOf(task.Status),
            sprint = task.Sprint,
            sprint_name = task.SprintRelation.Value?.Name,
            jira_issue = task.JiraIssue,
            link = task.Link,
            created_at = span.CreatedAt,
            started_at = span.StartedAt,
            ended_at = span.EndedAt,
            initial_category = span.InitialCategory,
            changes = span.Changes,
        };


    // By task, oldest first
    static async Task<Dictionary<long, List<StatusChange>>> StatusChanges(long workspace)
    {
        var changes = new Dictionary<long, List<StatusChange>>();
        var lines = await History.Select()
            .Where("workspace", workspace)
            .Where("type", StatusChanged)
            .Order("id", "ASC")
            .FetchAsync();

        foreach (var line in lines)
        {
            if (line.Task is not { } task)
                continue;

            var details = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(line.Details) ?? [];
            var from = StatusOf(details, "from");
            var to = StatusOf(details, "to");
            changes.TryAdd(task, []);
            changes[task].Add(new StatusChange(line.CreatedAt, from, to, CategoryOf(from), CategoryOf(to)));
        }

        return changes;
    }


    static string? StatusOf(Dictionary<string, JsonElement> details, string key) =>
        details.TryGetValue(key, out var status) && status.ValueKind == JsonValueKind.String
            ? status.GetString()
            : null;
}
