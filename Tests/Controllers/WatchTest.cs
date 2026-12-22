using System.Text.Json;
using App.Domain.Integrations;
using App.Domain.Watch;
using App.Models;
using Tests.Support;

namespace Tests.Controllers;

public sealed class WatchTest : TowerTestCase
{
    static Sprint NewSprint(long workspace, string state = "active") =>
        new Sprint
        {
            Workspace = workspace,
            Name = state,
            State = state,
            CreatedAt = DateTime.UtcNow,
        }.Save();


    static Integration NewIntegration(long workspace) =>
        Integration.Select()
            .Where("workspace", workspace)
            .First()
        ?? (Integration)Integration.Factory().Create(new Dictionary<string, object?> { ["workspace"] = workspace })!;


    static JiraIssue NewIssue(long workspace, string key) =>
        new JiraIssue
        {
            Workspace = workspace,
            Integration = NewIntegration(workspace).Id,
            ExternalId = key,
            IssueKey = key,
            Summary = key,
            Url = $"https://jira.test/browse/{key}",
            Project = "Platform",
            IssueType = "Story",
            StatusId = "3",
            Status = "WIP",
            StatusCategory = "in_progress",
            Tracked = true,
            SyncedAt = DateTime.UtcNow,
        }.Save();


    static TaskModel
        NewTask(long workspace, long? sprint, string title, string status = "in_progress", string? key = null) =>
        new TaskModel
        {
            Workspace = workspace,
            Sprint = sprint,
            Title = title,
            Description = "",
            Status = status,
            Position = 0,
            JiraIssue = key is null ? null : NewIssue(workspace, key).Id,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        }.Save();


    static PullRequest
        NewPullRequest(
            long workspace,
            string number,
            string branch,
            string title = "Change",
            string state = PullRequestData.StateOpen) =>
        new PullRequest
        {
            Workspace = workspace,
            Integration = NewIntegration(workspace).Id,
            ExternalId = number,
            Repository = "acme/api",
            SourceBranch = branch,
            TargetBranch = "main",
            SourceCommit = "abc",
            Url = $"https://forge.test/{number}",
            Title = title,
            Author = "Ada",
            State = state,
            Draft = false,
            CommentCount = 0,
            PipelineStatus = PullRequestData.PipelineSuccess,
            SyncedAt = DateTime.UtcNow,
        }.Save();


    static void Review(PullRequest pullRequest, string user, string status) =>
        new PullRequestApprovals
        {
            PullRequest = pullRequest.Id,
            ExternalUserId = user,
            DisplayName = user,
            Status = status,
        }.Save();


    async Task<JsonElement> Watch(long workspace) =>
        (await Get($"/api/workspaces/{workspace}/watch")).AssertOk().Json();


    static List<string?> Texts(JsonElement list, string field) =>
        [.. list.EnumerateArray().Select(item => item.GetProperty(field).GetString())];


    [Fact]
    public async Task TheWindowListsTheUnfinishedTasksOfTheActiveSprints()
    {
        var workspace = WorkspaceOf(await LoginAs()).Id;
        var active = NewSprint(workspace).Id;
        NewTask(workspace, active, "Shown", key: "PLAT-1");
        NewTask(workspace, active, "Without issue");
        NewTask(workspace, active, "Done", "done");
        NewTask(workspace, active, "Cancelled", "cancelled");
        NewTask(workspace, NewSprint(workspace, "planned").Id, "Planned");
        NewTask(workspace, null, "Backlog");

        var watched = await Watch(workspace);

        Assert.Equal($"/workspaces/{workspace}/devices", watched.GetProperty("socket").GetString());
        Assert.Equal(["Shown", "Without issue"], Texts(watched.GetProperty("tickets"), "title"));
        Assert.Equal(["PLAT-1", null], Texts(watched.GetProperty("tickets"), "key"));
        Assert.Equal(["WIP", null], Texts(watched.GetProperty("tickets"), "jira_status"));
    }


    [Fact]
    public async Task ATicketCarriesItsOpenPullRequests()
    {
        var workspace = WorkspaceOf(await LoginAs()).Id;
        NewTask(workspace, NewSprint(workspace).Id, "Pay again", key: "PLAT-1");
        var byBranch = NewPullRequest(workspace, "1", "feat/plat-1-pay");
        NewPullRequest(workspace, "2", "pay", "PLAT-1 pay again");
        NewPullRequest(workspace, "3", "feat/PLAT-12");
        NewPullRequest(workspace, "4", "feat/XPLAT-1");
        NewPullRequest(workspace, "5", "feat/PLAT-1", state: PullRequestData.StateMerged);
        Review(byBranch, "bob", PullRequestData.ReviewApproved);
        Review(byBranch, "carol", PullRequestData.ReviewApproved);
        Review(byBranch, "dan", PullRequestData.ReviewPending);

        var pullRequests = (await Watch(workspace)).GetProperty("tickets")[0].GetProperty("pull_requests");

        Assert.Equal(["1", "2"], Texts(pullRequests, "number"));
        Assert.Equal(
            [2, 0],
            pullRequests.EnumerateArray().Select(pullRequest => pullRequest.GetProperty("approvals").GetInt32()));
        Assert.Equal(["success", "success"], Texts(pullRequests, "pipeline_status"));
    }


    [Fact]
    public async Task TheWindowFollowsItsWorkspaceNotTheOneOfTheSession()
    {
        var first = WorkspaceOf(await LoginAs()).Id;
        NewTask(first, NewSprint(first).Id, "Of the first");
        var second = (await PostJson("/api/workspaces", new { name = "Second" })).AssertCreated()
            .Json()
            .GetProperty("id")
            .GetInt64();
        (await PutJson("/api/workspaces/current", new { workspace = second })).AssertOk();

        Assert.Equal(["Of the first"], Texts((await Watch(first)).GetProperty("tickets"), "title"));
        Assert.Empty((await Watch(second)).GetProperty("tickets").EnumerateArray());
    }


    [Fact]
    public async Task OnlyAMemberWatchesAWorkspace()
    {
        var workspace = WorkspaceOf(await CreateUser("bob@tower.test")).Id;
        (await Get($"/api/workspaces/{workspace}/watch")).AssertUnauthorized();

        await LoginAs();
        (await Get($"/api/workspaces/{workspace}/watch")).AssertNotFound();
    }


    [Fact]
    public async Task AStatusIsSetByKeyOrByTaskAndRemoved()
    {
        var workspace = WorkspaceOf(await LoginAs()).Id;
        var task = NewTask(workspace, NewSprint(workspace).Id, "Pay again", key: "PLAT-1");
        var signals = await SentSignals.Listen();

        var set = (await PutJson(
                "/api/watch/plat-1/status",
                new
                {
                    text = "Review en cours",
                    state = "working",
                })).AssertOk()
            .Json();
        Assert.Equal("PLAT-1", set.GetProperty("key").GetString());
        var ticket = (await Watch(workspace)).GetProperty("tickets")[0];
        Assert.Equal("Review en cours", ticket.GetProperty("agent_status").GetString());
        Assert.Equal("working", ticket.GetProperty("agent_state").GetString());
        Assert.NotEqual(JsonValueKind.Null, ticket.GetProperty("agent_status_at").ValueKind);
        Assert.Equal("in_progress", (await TaskModel.FindAsync(task.Id))!.Status);

        (await PutJson(
            "/api/watch/PLAT-1/status",
            new
            {
                text = "Review en cours",
                state = "working",
            })).AssertOk();
        Assert.Equal(
            1,
            History.Select()
                .Where("type", WatchService.StatusChanged)
                .Count());
        Assert.Single(signals.OfType("history.created"));

        (await PutJson(
            $"/api/watch/{task.Id}/status",
            new
            {
                text = (string?)null,
                state = "done",
            })).AssertOk();
        ticket = (await Watch(workspace)).GetProperty("tickets")[0];
        Assert.Equal(JsonValueKind.Null, ticket.GetProperty("agent_status").ValueKind);
        Assert.Equal(JsonValueKind.Null, ticket.GetProperty("agent_state").ValueKind);
        Assert.Equal(JsonValueKind.Null, ticket.GetProperty("agent_status_at").ValueKind);
    }


    [Fact]
    public async Task AnInvalidStatusIsRefused()
    {
        var workspace = WorkspaceOf(await LoginAs()).Id;
        NewTask(workspace, NewSprint(workspace).Id, "Pay again", key: "PLAT-1");
        var elsewhere = NewTask(WorkspaceOf(await CreateUser("bob@tower.test")).Id, null, "Of Bob");

        (await PutJson("/api/watch/PLAT-1/status", new { text = "" })).AssertUnprocessableContent();
        (await PutJson("/api/watch/PLAT-1/status", new { text = new string('a', 201) })).AssertUnprocessableContent();
        (await PutJson(
            "/api/watch/PLAT-1/status",
            new
            {
                text = "Fine",
                state = "unknown",
            })).AssertUnprocessableContent();
        (await PutJson("/api/watch/PLAT-2/status", new { text = "Fine" })).AssertNotFound();
        (await PutJson($"/api/watch/{elsewhere.Id}/status", new { text = "Fine" })).AssertNotFound();
    }
}
