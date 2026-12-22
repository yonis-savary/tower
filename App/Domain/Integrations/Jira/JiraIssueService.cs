using App.Domain.Events;
using App.Domain.Histories;
using App.Domain.Integrations.Jira.Changes;
using App.Domain.Tasks;
using App.Helpers;
using App.Models;
using Cube.Data;
using Cube.Data.Sql;

namespace App.Domain.Integrations.Jira;

public sealed class JiraIssueService(
    IntegrationService integrations,
    TaskService tasks,
    EventService events,
    IntegrationEvents integrationEvents,
    StatusChanged statusChanged,
    DateTimeConfiguration dates)
{
    public const string DiscussEvent = "ai.discuss";
    const int TaskTitleLength = 255;


    // With the links to their profiles. `mine` keeps those of the Jira account of the integration
    public async Task<Bunch<JiraIssue>> ListIssues(
        long workspace,
        bool mine = false,
        string? statusCategory = null,
        long? profile = null)
    {
        var account = mine ? await AccountOf(workspace) : null;
        if (mine && account is null)
            return Bunch.Wrap<JiraIssue>([]);

        var query = JiraIssue.Select(["profiles"])
            .Where("workspace", workspace)
            .Order("id", "DESC");
        if (statusCategory is not null)
            query.Where("status_category", statusCategory);
        if (account is not null)
            query.Where("assignee_id", account);
        if (profile is not null)
        {
            var issuesOfProfile = Query.Select("jira_issue_profile")
                .SelectField("jira_issue", "jira_issue_profile")
                .Where("jira_profile", profile, table: "jira_issue_profile");
            query.WhereIn("id", issuesOfProfile);
        }

        return await query.ToBunchAsync();
    }


    public async Task<string?> AccountOf(long workspace) =>
        await integrations.FindJira(workspace) is { } integration
            ? IntegrationService.JiraAccountOf(integration)
            : null;


    public Task<JiraIssue?> FindIssue(long workspace, long id) =>
        JiraIssue.FindWhereAsync(
            new Dictionary<string, object?>
            {
                ["id"] = id,
                ["workspace"] = workspace,
            });


    public async Task<IReadOnlyList<JiraTransition>> Transitions(JiraIssue issue) =>
        await (await Provider(issue)).Transitions(issue.IssueKey);


    // Jira's refusal, null once applied
    public async Task<string?> Transition(JiraIssue issue, long user, string transitionId)
    {
        var provider = await Provider(issue);
        if (await provider.Transition(issue.IssueKey, transitionId) is { } refusal)
            return refusal;

        if (await provider.Issue(issue.IssueKey) is not { } current)
            return null;

        var before = issue.ToData();
        // Stored right away, so the next sync sees no change and does not announce it a second time. A subtask keeps
        // the sprint and the assignee the board gives it: only its status is taken from the reading
        if (issue.Parent is null)
            issue.CopyFrom(current);
        else
            issue.CopyStatusFrom(current);
        await issue.SaveAsync();

        var integration = await Integration.FindAsync(issue.Integration);
        if (issue.Parent is not null || integration is null
                                     || issue.AssigneeId != IntegrationService.JiraAccountOf(integration))
            return null;

        var lines = new List<History>();
        foreach (var change in statusChanged.Detect(before, current))
            lines.Add(await integrationEvents.LogIssue(issue, change, HistoryService.OriginUser, user));
        await integrationEvents.Announce(lines);

        return null;
    }


    // Null when the issue already has a task
    public async Task<TaskModel?> CreateTask(JiraIssue issue, long user)
    {
        if (await TaskModel.ExistsWhereAsync(new Dictionary<string, object?> { ["jira_issue"] = issue.Id }))
            return null;

        var title = $"{issue.IssueKey} {issue.Summary}";
        if (title.Length > TaskTitleLength)
            title = title[..TaskTitleLength];

        // With several active sprints, choosing one is up to the user: the task waits in the backlog
        var sprint = (await tasks.SoleActiveSprint(issue.Workspace))?.Id;

        return await tasks.CreateTask(issue.Workspace, user, title, issue.Url, sprint, issue.Id);
    }


    // Null when Jira does not know the issue anymore
    public async Task<History?> Discuss(JiraIssue issue, long user)
    {
        if (await (await Provider(issue)).IssueContent(issue.IssueKey) is not { } content)
            return null;

        var payload = new Dictionary<string, object?> { ["source"] = IntegrationEvents.SourceJira };
        foreach (var (key, value) in ContentPayload(content))
            payload[key] = value;

        return await events.TriggerAsUser(issue.Workspace, user, DiscussEvent, JsonPayload.Of(payload));
    }


    public async Task<JiraIssueContent?> Content(long workspace, string key) =>
        await ProviderOf(workspace) is { } provider ? await provider.IssueContent(key) : null;


    // The issues the account of the integration worked on during [start, end[, read from Jira, without those a task of
    // the workspace is linked to: the task already tells their story. A status is classified by the boards of the
    // profiles: their first column is to do, their last one done. Oldest start first, null without Jira integration
    public async Task<object?> WorkedIssues(long workspace, DateTime start, DateTime end)
    {
        if (await ProviderOf(workspace) is not { } provider)
            return null;

        // Jira reads the period in the timezone of the account, taken as the one of the application
        var worked = await provider.WorkedIssues(
            dates.ToApplicationTime(start).DateTime,
            dates.ToApplicationTime(end).DateTime);
        var linkedIssues = Query.Select("task")
            .SelectField("jira_issue", "task")
            .Where("workspace", workspace, table: "task");
        var issuesWithTask = await JiraIssue.Select()
            .WhereIn("id", linkedIssues)
            .FetchAsync();
        var withTask = issuesWithTask.Select(issue => issue.IssueKey).ToHashSet();
        var categories = await BoardCategories(workspace);
        IReadOnlyDictionary<string, string>? siteCategories = null;

        async Task<string> CategoryOf(string? statusId)
        {
            if (statusId is not null && categories.TryGetValue(statusId, out var category))
                return category;

            // A status no board shows: Jira's own category, read once
            siteCategories ??= await provider.StatusCategories();
            return siteCategories.GetValueOrDefault(statusId ?? "") ?? TimelineSpan.Todo;
        }

        var issues = new List<(TimelineSpan Span, object Entry)>();
        foreach (var issue in worked.Issues)
        {
            if (withTask.Contains(issue.Key))
                continue;

            var category = categories.GetValueOrDefault(issue.StatusId) ?? issue.StatusCategory;
            var changes = new List<StatusChange>();
            foreach (var change in issue.Changes)
                changes.Add(
                    new StatusChange(
                        change.At,
                        change.From,
                        change.To,
                        await CategoryOf(change.FromId),
                        await CategoryOf(change.ToId)));

            if (TimelineSpan.Place(changes, category, issue.Created, issue.Resolved, start, end) is not { } span)
                continue;

            issues.Add(
                (span, new
                {
                    key = issue.Key,
                    summary = issue.Summary,
                    url = issue.Url,
                    project = issue.Project,
                    issue_type = issue.IssueType,
                    status = issue.Status,
                    status_category = category,
                    created_at = span.CreatedAt,
                    started_at = span.StartedAt,
                    ended_at = span.EndedAt,
                    initial_category = span.InitialCategory,
                    changes = span.Changes,
                }));
        }

        return new
        {
            issues = issues.OrderBy(issue => issue.Span.StartedAt ?? issue.Span.CreatedAt ?? DateTime.UtcNow)
                .Select(issue => issue.Entry)
                .ToList(),
            truncated = worked.Truncated,
        };
    }


    // The category of the statuses the boards of the profiles show, by status id
    static async Task<Dictionary<string, string>> BoardCategories(long workspace)
    {
        var categories = new Dictionary<string, string>();
        var profiles = await JiraProfile.Select()
            .Where("workspace", workspace)
            .Order("id", "ASC")
            .FetchAsync();

        foreach (var profile in profiles)
        {
            var columns = profile.ColumnList;
            for (var index = 0; index < columns.Count; index++)
            {
                var category = index == columns.Count - 1 ? TimelineSpan.Done :
                    index == 0 ? TimelineSpan.Todo : TimelineSpan.InProgress;
                foreach (var id in columns[index].StatusIds)
                    categories.TryAdd(id, category);
            }

            foreach (var id in profile.DoneStatusList)
                categories[id] = TimelineSpan.Done;
        }

        return categories;
    }


    public async Task<JiraAttachment?> Attachment(long workspace, string id) =>
        await ProviderOf(workspace) is { } provider ? await provider.Attachment(id) : null;


    public async Task<byte[]> AttachmentContent(long workspace, JiraAttachment attachment) =>
        await (await ProviderOf(workspace))!.AttachmentContent(attachment.Id);


    public static Dictionary<string, object?> ContentPayload(JiraIssueContent content) =>
        new()
        {
            ["key"] = content.Issue.Key,
            ["url"] = content.Issue.Url,
            ["summary"] = content.Issue.Summary,
            ["project"] = content.Issue.Project,
            ["issue_type"] = content.Issue.IssueType,
            ["priority"] = content.Issue.Priority,
            ["status"] = content.Issue.Status,
            ["sprint"] = content.Issue.Sprint?.Name,
            ["assignee"] = content.Assignee,
            ["reporter"] = content.Reporter,
            ["labels"] = content.Labels,
            ["description"] = content.Description,
            ["comments"] = content.Comments.Select(comment => new
                {
                    author = comment.Author,
                    created = comment.Created,
                    body = comment.Body,
                })
                .ToList(),
            ["attachments"] = content.Attachments.Select(attachment => new
                {
                    id = attachment.Id,
                    filename = attachment.Filename,
                    mime_type = attachment.MimeType,
                    size = attachment.Size,
                    created = attachment.Created,
                    author = attachment.Author,
                })
                .ToList(),
        };


    async Task<JiraProvider?> ProviderOf(long workspace) =>
        await integrations.FindJira(workspace) is { } integration ? integrations.JiraProviderFor(integration) : null;


    async Task<JiraProvider> Provider(JiraIssue issue) =>
        integrations.JiraProviderFor(
            await Integration.FindAsync(issue.Integration)
            ?? throw new InvalidOperationException($"The integration of the issue {issue.Id} is gone"));
}
