using System.Text.RegularExpressions;
using App.Domain.Histories;
using App.Domain.Integrations;
using App.Domain.Tasks;
using App.Models;

namespace App.Domain.Watch;

public sealed class WatchService(TaskService tasks, HistoryService history)
{
    public const string StatusChanged = "watch.status_changed";

    public static readonly IReadOnlyList<string> States = ["working", "waiting", "blocked", "done"];

    static readonly IReadOnlyList<string> FinishedStatuses = [TaskService.StatusDone, TaskService.StatusCancelled];


    // The unfinished tasks of the active sprints, oldest sprint first, in the order of the board
    public async Task<IReadOnlyList<WatchedTicket>> Tickets(long workspace)
    {
        var sprints = await Sprint.Select()
            .Where("workspace", workspace)
            .Where("state", TaskService.SprintActive)
            .Order("id", "ASC")
            .FetchAsync();
        var bySprint = (await tasks.ListTasks(workspace)).ToLookup(task => task.Sprint);
        var watched = sprints
            .SelectMany(sprint => bySprint[sprint.Id])
            .Where(task => !FinishedStatuses.Contains(task.Status))
            .ToList();

        var pullRequests = await OpenPullRequests(workspace);
        return [.. watched.Select(task => new WatchedTicket(task, PullRequestsOf(task, pullRequests)))];
    }


    // `ticket` is the key of a Jira issue, or the id of a task
    public async Task<TaskModel?> FindTicket(long workspace, string ticket)
    {
        if (long.TryParse(ticket, out var id))
            return await tasks.FindTask(workspace, id) is { } task
                ? await task.LoadAsync(TaskService.TaskRelations)
                : null;

        return (await tasks.ListTasks(workspace))
            .FirstOrDefault(candidate => string.Equals(
                candidate.JiraIssueRelation.Value?.IssueKey,
                ticket,
                StringComparison.OrdinalIgnoreCase));
    }


    // A null text removes the status
    public async Task<TaskModel> SetStatus(TaskModel task, long user, string? text, string? state)
    {
        var shownState = text is null ? null : state;
        var changed = task.AgentStatus != text || task.AgentState != shownState;

        task.AgentStatus = text;
        task.AgentState = shownState;
        task.AgentStatusAt = text is null ? null : DateTime.UtcNow;
        await task.SaveAsync();

        if (changed)
            await history.Log(
                task.Workspace,
                StatusChanged,
                new Dictionary<string, object?>
                {
                    ["title"] = task.Title,
                    ["text"] = text,
                    ["state"] = shownState,
                },
                user: user,
                task: task.Id);

        return task;
    }


    static async Task<IReadOnlyList<WatchedPullRequest>> OpenPullRequests(long workspace)
    {
        var open = await PullRequest.Select(["approvals"])
            .Where("workspace", workspace)
            .Where("state", PullRequestData.StateOpen)
            .Order("id", "ASC")
            .FetchAsync();

        return
        [
            .. open.Select(pullRequest => new WatchedPullRequest(
                pullRequest,
                pullRequest.Approvals.Values.Count(approval => approval.Status == PullRequestData.ReviewApproved)))
        ];
    }


    static IReadOnlyList<WatchedPullRequest> PullRequestsOf(
        TaskModel task,
        IReadOnlyList<WatchedPullRequest> pullRequests)
    {
        if (task.JiraIssueRelation.Value?.IssueKey is not { } key)
            return [];

        // ABC-12 must match neither ABC-123 nor XABC-12
        var pattern = new Regex(
            $"(^|[^a-z0-9]){Regex.Escape(key)}(?![0-9])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return
        [
            .. pullRequests.Where(watched =>
                pattern.IsMatch(watched.PullRequest.SourceBranch) || pattern.IsMatch(watched.PullRequest.Title))
        ];
    }
}
