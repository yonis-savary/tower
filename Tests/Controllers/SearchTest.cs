using System.Text.Json;
using App.Domain.Integrations;
using App.Models;
using Tests.Support;

namespace Tests.Controllers;

public sealed class SearchTest : TowerTestCase
{
    async Task<List<JsonElement>> Search(string text) =>
    [
        .. (await Get($"/api/search?q={Uri.EscapeDataString(text)}")).AssertOk()
        .Json()
        .EnumerateArray()
    ];


    static List<string?> TypesOf(IEnumerable<JsonElement> results) =>
        [.. results.Select(result => result.GetProperty("type").GetString())];


    static void Fill(long workspace, long user)
    {
        var bitbucket = Integration.Factory()
            .Create(
                new Dictionary<string, object?>
                {
                    ["workspace"] = workspace,
                    ["type"] = IntegrationService.TypeBitbucket,
                });
        var jira = Integration.Factory()
            .Create(
                new Dictionary<string, object?>
                {
                    ["workspace"] = workspace,
                    ["type"] = IntegrationService.TypeJira,
                });

        PullRequest.Factory()
            .Create(
                new Dictionary<string, object?>
                {
                    ["workspace"] = workspace,
                    ["integration"] = bitbucket.Id,
                    ["title"] = "Login form, merged",
                    ["state"] = PullRequestData.StateMerged,
                    ["url"] = "https://bitbucket.org/acme/app/pull-requests/1",
                });
        PullRequest.Factory()
            .Create(
                new Dictionary<string, object?>
                {
                    ["workspace"] = workspace,
                    ["integration"] = bitbucket.Id,
                    ["title"] = "Login form",
                    ["state"] = PullRequestData.StateOpen,
                    ["url"] = "https://bitbucket.org/acme/app/pull-requests/2",
                });
        JiraIssue.Factory()
            .Create(
                new Dictionary<string, object?>
                {
                    ["workspace"] = workspace,
                    ["integration"] = jira.Id,
                    ["parent"] = null,
                    ["issue_key"] = "APP-42",
                    ["summary"] = "The login form refuses accents",
                    ["tracked"] = true,
                    ["status_category"] = "in_progress",
                });
        TaskModel.Factory()
            .Create(
                new Dictionary<string, object?>
                {
                    ["workspace"] = workspace,
                    ["sprint"] = null,
                    ["jira_issue"] = null,
                    ["title"] = "Write the LOGIN tests",
                    ["status"] = "todo",
                });
        QuickAction.Factory()
            .Create(
                new Dictionary<string, object?>
                {
                    ["workspace"] = workspace,
                    ["name"] = "Deploy login",
                    ["type"] = "deploy.login",
                    ["description"] = null,
                });
        DocPage.Factory()
            .Create(
                new Dictionary<string, object?>
                {
                    ["workspace"] = workspace,
                    ["parent"] = null,
                    ["title"] = "Architecture",
                    ["content"] = "The login goes through the gateway",
                    ["archived_at"] = null,
                    ["created_by"] = user,
                    ["updated_by"] = user,
                });
    }


    [Fact]
    public async Task TheRouteRequiresAuthentication() => (await Get("/api/search?q=login")).AssertUnauthorized();


    [Fact]
    public async Task EveryTypeIsFoundInItsOrderAndTheUnfinishedFirst()
    {
        var user = await LoginAs();
        Fill(WorkspaceOf(user).Id, user.Id);

        var results = await Search("login");

        Assert.Equal(
            ["merge_request", "merge_request", "jira_issue", "task", "quick_action", "doc_page"],
            TypesOf(results));
        Assert.Equal(
            ["Login form", "Login form, merged"],
            results.Take(2).Select(result => result.GetProperty("title").GetString()));
        Assert.Equal([false, true], results.Take(2).Select(result => result.GetProperty("done").GetBoolean()));
        Assert.Equal("https://bitbucket.org/acme/app/pull-requests/2", results[0].GetProperty("url").GetString());
        Assert.Equal(
            $"APP-42 · {JiraIssue.FindWhere(new Dictionary<string, object?> { ["issue_key"] = "APP-42" })!.Status}",
            results[2].GetProperty("detail").GetString());
        Assert.Equal(
            ["APP-42"],
            (await Search("app-4")).Select(result => result.GetProperty("detail")
                .GetString()!
                .Split(" · ")[0]));
        // A LIKE wildcard is searched as itself
        Assert.Empty(await Search("%_"));
    }


    [Fact]
    public async Task AHiddenSectionIsNotSearched()
    {
        var user = await LoginAs();
        var workspace = WorkspaceOf(user).Id;
        Fill(workspace, user.Id);
        (await PutJson(
            $"/api/workspaces/{workspace}",
            new
            {
                name = "Pro",
                accent_color = (string?)null,
                sections = new[] { "tasks", "documentation" },
            })).AssertOk();

        Assert.Equal(["task", "quick_action", "doc_page"], TypesOf(await Search("login")));
    }


    [Fact]
    public async Task OnlyTheCurrentWorkspaceIsSearched()
    {
        var user = await LoginAs();
        var other = new Workspace
        {
            Name = "Other",
            Author = user.Id,
        }.Save();
        Fill(other.Id, user.Id);

        Assert.Empty(await Search("login"));
    }


    [Fact]
    public async Task ResultsAreLimitedPerType()
    {
        var user = await LoginAs();
        for (var index = 0; index < 7; index++)
            TaskModel.Factory()
                .Create(
                    new Dictionary<string, object?>
                    {
                        ["workspace"] = WorkspaceOf(user).Id,
                        ["sprint"] = null,
                        ["jira_issue"] = null,
                        ["title"] = $"Task {index}",
                        ["status"] = "todo",
                    });

        Assert.Equal(5, (await Search("task")).Count);
    }


    [Fact]
    public async Task TooShortATextIsRefused()
    {
        await LoginAs();

        (await Get("/api/search?q=a")).AssertUnprocessableContent();
        (await Get("/api/search")).AssertUnprocessableContent();
    }
}
