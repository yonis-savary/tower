using App.Domain.Integrations.Jira;
using App.Domain.Tasks;
using App.Infrastructure.Mcp;
using App.Middlewares;
using App.Requests.Integrations;
using App.Requests.Tasks;
using App.Resources;
using Cube.Data;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class JiraIssueController(
    Authentication authentication,
    JiraIssueService issues,
    JiraProfileService profiles,
    JiraIssueResource resource,
    JiraProfileResource profileResource,
    TaskResource taskResource,
    DateTimeConfiguration dates) : Controller
{
    const string IssueKey = "{[A-Za-z][A-Za-z0-9_]*-[0-9]+:key}";

    // A base64 image above this is refused by most model APIs
    const int MaxAttachmentBytes = 5 * 1024 * 1024;


    public override void Routes(Router router) =>
        router.Group(
            "/api",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Get("/jira/profiles", Profiles),
                Route.Get("/jira/issues", List),
                Route.Get("/jira/worked-issues", Worked),
                Route.Get($"/jira/issues/{IssueKey}", Read),
                Route.Get("/jira/issues/{int:issue}/transitions", Transitions),
                Route.Get("/jira/attachments/{int:attachment}", Attachment),
                Route.Post("/jira/issues/{int:issue}/transitions", Transition),
                Route.Post("/jira/issues/{int:issue}/task", CreateTask),
                Route.Post("/jira/issues/{int:issue}/discuss", Discuss),
            ]);


    [Endpoint(
        "List Jira issues",
        Description = "The unfinished issues of the Jira profiles (`tracked`), whoever they are assigned to, with the ids of the profiles showing each one in `profiles`, and the issues kept because a task is linked to them. The subtasks of these issues, done or not, carry the id of their issue in `parent` and their own assignee. A board often holds hundreds: narrow with `profile` (see list_jira_profiles), `mine` (assigned to the Jira account of the integration) and `status_category`",
        OperationId = "listJiraIssues")]
    [ResourceResponse(
        typeof(JiraIssueResource),
        IsArray = true,
        Description = "The stored issues")]
    [McpTool("list_jira_issues")]
    public async Task<object> List(ListJiraIssuesRequest request) =>
        resource.Of(
            await issues.ListIssues(
                await CurrentWorkspaceId(),
                request.Validated<bool?>("mine") ?? false,
                request.Validated<string?>("status_category"),
                request.Validated<long?>("profile")));


    [Endpoint(
        "List worked Jira issues",
        Description = "The Jira issues the account of the integration was assigned to between two days, both included (92 days at most), read from Jira, done or not, on a followed board or not: those in progress at some point of the period, or finished during it. A status is classified by the boards of the profiles: their first column is `todo`, their last one `done`, the others `in_progress` (Jira's own category for a status no board shows). Issues linked to a task are left out: get_task_timeline shows them. Each one has `created_at`, `started_at` (when it first left todo), `ended_at` (when it reached done, null while it is not), `initial_category` (at the start of the period) and its status changes during the period in `changes`. The 100 most recently updated at most: `truncated` says when there were more",
        OperationId = "listWorkedJiraIssues")]
    [RawResponse(
        Json = """{"issues": [{"key": "PLAT-12", "summary": "Pay again", "url": "https://example.atlassian.net/browse/PLAT-12", "project": "Platform", "issue_type": "Story", "status": "Done", "status_category": "done", "created_at": "2026-09-01T10:00:00+02:00", "started_at": "2026-11-03T10:00:00+01:00", "ended_at": "2026-11-06T15:30:00+01:00", "initial_category": "todo", "changes": [{"at": "2026-11-03T10:00:00+01:00", "from": "To Do", "to": "In Progress", "from_category": "todo", "to_category": "in_progress"}]}], "truncated": false}""",
        Description = "The issues of the period")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "No Jira integration"}""",
        Description = "The workspace has no Jira integration")]
    [RawResponse(
        Status = StatusCode.BadGateway,
        Json = """{"error": "Jira answered 401 on /rest/api/3/search/jql"}""",
        Description = "Jira could not be read")]
    [McpTool("list_worked_jira_issues")]
    public async Task<object> Worked(TimelineRequest request)
    {
        object? worked;
        try
        {
            worked = await issues.WorkedIssues(await CurrentWorkspaceId(), request.Start(dates), request.End(dates));
        }
        catch (InvalidOperationException failure)
        {
            return Response.Json(new { error = failure.Message }, StatusCode.BadGateway);
        }

        return worked ?? Response.Json(new { error = "No Jira integration" }, StatusCode.NotFound);
    }


    [Endpoint(
        "List Jira profiles",
        Description = "The Jira account of the token, and the profiles of the workspace, oldest first: each one follows a board, narrowed by an optional JQL condition. A profile without name shows its board name. Its columns are those of its board in their order, with the ids of the statuses each one holds, the last one being its \"done\". Read on each sync",
        OperationId = "listJiraProfiles")]
    [RawResponse(
        Json = """{"account_id": "5b10a2844c20165700ede21g", "profiles": [{"id": 1, "name": "Billing team", "board": 12, "board_name": "PLAT board", "jql": "component = Billing", "columns": [{"name": "In Review", "statuses": ["10002", "10007"]}]}]}""",
        NullableKeys = ["account_id", "profiles.*.name", "profiles.*.board_name", "profiles.*.jql"],
        Description = "The account, null before the first sync, and the profiles, without columns before their first sync")]
    [McpTool("list_jira_profiles")]
    public async Task<object> Profiles(Request request)
    {
        var workspace = await CurrentWorkspaceId();

        return new
        {
            account_id = await issues.AccountOf(workspace),
            profiles = profileResource.Of(await profiles.ListFor(workspace)),
        };
    }


    [Endpoint(
        "Read Jira issue",
        Description = "Reads an issue from Jira by its key, on the board or not: its description and last 20 comments in Jira wiki text, its labels and the list of its attachments",
        OperationId = "readJiraIssue")]
    [RawResponse(
        Json = """{"key": "PLAT-12", "url": "https://example.atlassian.net/browse/PLAT-12", "summary": "Pay again", "project": "Platform", "issue_type": "Story", "priority": "High", "status": "In Progress", "sprint": "Sprint 4", "assignee": "Alice", "reporter": "Bob", "labels": ["billing"], "description": "h2. Context", "comments": [{"author": "Bob", "created": "2026-11-10T10:00:00.000+0100", "body": "Remark"}], "attachments": [{"id": "10200", "filename": "mockup.png", "mime_type": "image/png", "size": 48213, "created": "2026-11-10T10:00:00.000+0100", "author": "Bob"}]}""",
        Description = "The issue")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Issue not found"}""",
        Description = "No Jira integration, or Jira does not know this issue")]
    [McpTool("get_jira_issue")]
    public async Task<object> Read(Request request, string key) =>
        await issues.Content(await CurrentWorkspaceId(), key.ToUpperInvariant()) is { } content
            ? JiraIssueService.ContentPayload(content)
            : IssueNotFound();


    [Endpoint(
        "Download Jira attachment",
        Description = "Downloads an attachment of a Jira issue, as listed by readJiraIssue, of 5 MiB at most",
        OperationId = "downloadJiraAttachment")]
    [RawResponse(
        MimeType = "application/octet-stream",
        Description = "The attachment, with the type Jira gives it")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Attachment not found"}""",
        Description = "No Jira integration, or Jira does not know this attachment")]
    [RawResponse(
        Status = StatusCode.ContentTooLarge,
        Json = """{"error": "Attachment too large"}""",
        Description = "Over 5 MiB")]
    [McpTool("get_jira_attachment")]
    public async Task<Response> Attachment(Request request, long attachment)
    {
        var workspace = await CurrentWorkspaceId();
        if (await issues.Attachment(workspace, attachment.ToString()) is not { } found)
            return Response.Json(new { error = "Attachment not found" }, StatusCode.NotFound);

        if (found.Size > MaxAttachmentBytes)
            return Response.Json(
                new { error = $"Attachment too large: {found.Size} bytes, {MaxAttachmentBytes} at most" },
                StatusCode.ContentTooLarge);

        return Response.Bytes(await issues.AttachmentContent(workspace, found), found.MimeType, found.Filename)
            // Its type is whatever Jira says, HTML or SVG included: never run as a page of Tower
            .WithHeaders(
                new Dictionary<string, string> { ["Content-Security-Policy"] = "default-src 'none'; sandbox" });
    }


    [Endpoint(
        "List Jira issue transitions",
        Description = "The transitions the Jira workflow allows from the current status of the issue, read from Jira",
        OperationId = "listJiraIssueTransitions")]
    [RawResponse(
        Json = """[{"id": "21", "name": "Start progress", "status_id": "10001", "status": "In Progress", "status_category": "in_progress"}]""",
        Description = "The transitions")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Issue not found"}""",
        Description = "No such issue in the current workspace")]
    [McpTool("list_jira_transitions")]
    public async Task<object> Transitions(Request request, long issue)
    {
        if (await issues.FindIssue(await CurrentWorkspaceId(), issue) is not { } found)
            return IssueNotFound();

        return (await issues.Transitions(found)).Select(transition => new
            {
                id = transition.Id,
                name = transition.Name,
                status_id = transition.StatusId,
                status = transition.Status,
                status_category = transition.StatusCategory,
            })
            .ToList();
    }


    [Endpoint(
        "Transition Jira issue",
        Description = "Applies a transition in Jira, then stores the new status of the issue",
        OperationId = "transitionJiraIssue")]
    [ResourceResponse(
        typeof(JiraIssueResource),
        Description = "The issue in its new status")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Issue not found"}""",
        Description = "No such issue in the current workspace")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "Field \"resolution\" is required."}""",
        Description = "Jira refused the transition, for example because it needs more fields")]
    [McpTool("transition_jira_issue", write: true)]
    public async Task<object> Transition(TransitionJiraIssueRequest request, long issue)
    {
        if (await issues.FindIssue(await CurrentWorkspaceId(), issue) is not { } found)
            return IssueNotFound();

        var refusal = await issues.Transition(
            found,
            CurrentUserId(authentication),
            request.Validated<string>("transition")!);
        return refusal is null
            ? resource.Of(found)
            : Response.Json(new { error = refusal }, StatusCode.UnprocessableContent);
    }


    [Endpoint(
        "Create task from Jira issue",
        Description = "Adds a task linked to the issue at the end of the active sprint when there is only one, at the end of the backlog otherwise",
        OperationId = "createTaskFromJiraIssue")]
    [ResourceResponse(
        typeof(TaskResource),
        With = ["_jira_issue"],
        Status = StatusCode.Created,
        Description = "The task")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Issue not found"}""",
        Description = "No such issue in the current workspace")]
    [RawResponse(
        Status = StatusCode.Conflict,
        Json = """{"error": "This issue already has a task"}""",
        Description = "An issue has one task at most")]
    [McpTool("create_task_from_jira_issue", write: true)]
    public async Task<Response> CreateTask(Request request, long issue)
    {
        if (await issues.FindIssue(await CurrentWorkspaceId(), issue) is not { } found)
            return IssueNotFound();

        return await issues.CreateTask(found, CurrentUserId(authentication)) is { } task
            ? Response.Json(taskResource.Of(await task.LoadAsync(TaskService.TaskRelations)), StatusCode.Created)
            : Response.Json(new { error = "This issue already has a task" }, StatusCode.Conflict);
    }


    [Endpoint(
        "Discuss Jira issue",
        Description = "Reads the issue from Jira (description, last comments...) and sends it to the connected devices as an `ai.discuss` event",
        OperationId = "discussJiraIssue")]
    [NoContentResponse("The event is sent")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Issue not found"}""",
        Description = "No such issue in the current workspace, or Jira does not know it anymore")]
    public async Task<Response> Discuss(Request request, long issue)
    {
        var found = await issues.FindIssue(await CurrentWorkspaceId(), issue);
        if (found is null || await issues.Discuss(found, CurrentUserId(authentication)) is null)
            return IssueNotFound();

        return Response.NoContent();
    }


    static Response IssueNotFound() => Response.Json(new { error = "Issue not found" }, StatusCode.NotFound);
}
