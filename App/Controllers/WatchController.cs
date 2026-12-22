using App.Channels;
using App.Domain.Watch;
using App.Domain.Workspaces;
using App.Infrastructure.Mcp;
using App.Middlewares;
using App.Models;
using App.Requests.Watch;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class WatchController(
    Authentication authentication,
    WatchService watch,
    WorkspaceService workspaces,
    WorkspaceDevicesChannel devicesChannel) : Controller
{
    public override void Routes(Router router)
    {
        router.Group(
            "/api",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Get("/workspaces/{int:workspace}/watch", Tickets),
                Route.Put("/watch/{ticket}/status", SetStatus),
            ]);
    }


    [Endpoint(
        "Watch workspace",
        Description = "What the Watch window of a workspace shows, whatever the workspace of the session : the unfinished tasks of its active sprints, with the status their agent gave, and the open merge requests naming their Jira key in their branch or title. `socket` is the path of the websocket telling when to read it again",
        OperationId = "watchWorkspace")]
    [RawResponse(
        Json = """{"name": "Work", "socket": "/workspaces/1/devices", "tickets": [{"task": 12, "key": "PLAT-12", "title": "Pay again", "url": "https://example.atlassian.net/browse/PLAT-12", "jira_status": "In Review", "agent_status": "Review in progress", "agent_state": "working", "agent_status_at": "2026-12-22T10:00:00+01:00", "pull_requests": [{"id": 4, "number": "87", "repository": "acme/api", "url": "https://github.com/acme/api/pull/87", "pipeline_status": "success", "approvals": 2}]}]}""",
        Description = "The tickets. `key`, `url`, `jira_status`, `agent_status`, `agent_state` and `agent_status_at` may be null")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Workspace not found"}""",
        Description = "The workspace does not exist or the user is not a member of it")]
    public async Task<object> Tickets(Request request, long workspace)
    {
        if (await workspaces.FindFor(CurrentUserId(authentication), workspace) is not { } found)
            return Response.Json(new { error = "Workspace not found" }, StatusCode.NotFound);

        return new
        {
            name = found.Name,
            socket = devicesChannel.GetPath(found.Id),
            tickets = (await watch.Tickets(found.Id)).Select(Output).ToList(),
        };
    }


    [Endpoint(
        "Set ticket status",
        Description = "Tells the user where your work on a ticket stands, in the Watch window they keep open. Purely informative : call it without asking for confirmation, each time the work moves to another step, waits for the user or ends. `ticket` is the key of a Jira issue that has a task in Tower (PLAT-12), or the id of a task. `text` is one short line (200 characters at most) in the language of the user, null to remove the status. `state` colors it : `working`, `waiting` (for the user), `blocked` or `done`. It replaces the previous status, and changes neither the task nor the Jira issue",
        OperationId = "setTicketStatus")]
    [RawResponse(
        Json = """{"task": 12, "key": "PLAT-12", "agent_status": "Review in progress", "agent_state": "working", "agent_status_at": "2026-12-22T10:00:00+01:00"}""",
        Description = "The status")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "No task for this ticket"}""",
        Description = "No such task in the current workspace, or a Jira issue without a task")]
    [McpTool("set_ticket_status", write: true)]
    public async Task<object> SetStatus(SetTicketStatusRequest request, string ticket)
    {
        if (await watch.FindTicket(await CurrentWorkspaceId(), ticket) is not { } found)
            return Response.Json(new { error = "No task for this ticket" }, StatusCode.NotFound);

        var task = await watch.SetStatus(
            found,
            CurrentUserId(authentication),
            request.Validated<string>("text"),
            request.Validated<string>("state"));
        return new
        {
            task = task.Id,
            key = task.JiraIssueRelation.Value?.IssueKey,
            agent_status = task.AgentStatus,
            agent_state = task.AgentState,
            agent_status_at = task.AgentStatusAt,
        };
    }


    static object Output(WatchedTicket ticket) =>
        new
        {
            task = ticket.Task.Id,
            key = ticket.Task.JiraIssueRelation.Value?.IssueKey,
            title = ticket.Task.Title,
            url = ticket.Task.JiraIssueRelation.Value?.Url,
            jira_status = ticket.Task.JiraIssueRelation.Value?.Status,
            agent_status = ticket.Task.AgentStatus,
            agent_state = ticket.Task.AgentState,
            agent_status_at = ticket.Task.AgentStatusAt,
            pull_requests = ticket.PullRequests.Select(watched => new
                {
                    id = watched.PullRequest.Id,
                    number = watched.PullRequest.ExternalId,
                    repository = watched.PullRequest.Repository,
                    url = watched.PullRequest.Url,
                    pipeline_status = watched.PullRequest.PipelineStatus,
                    approvals = watched.Approvals,
                })
                .ToList(),
        };
}
