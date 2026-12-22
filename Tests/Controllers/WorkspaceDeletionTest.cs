using System.Text.Json;
using App.Domain.Integrations;
using App.Models;
using Cube.Data;
using Cube.Data.Models;
using Cube.Web.Http;
using Tests.Support;

namespace Tests.Controllers;

public sealed class WorkspaceDeletionTest : TowerTestCase
{
    const string Png =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";


    static Dictionary<string, object?> Values(params (string Key, object? Value)[] values) =>
        values.ToDictionary(value => value.Key, value => value.Value);


    // One row of each kind the workspace holds, by model, with the rows that point at each other
    static List<(string Model, Func<Task<bool>> Exists)> Fill(long workspace, long user)
    {
        var sprint = Sprint.Factory().Create(Values(("workspace", workspace)));
        var jira = Integration.Factory()
            .Create(Values(("workspace", workspace), ("type", IntegrationService.TypeJira)));
        var bitbucket = Integration.Factory()
            .Create(Values(("workspace", workspace), ("type", IntegrationService.TypeBitbucket)));
        var issue = JiraIssue.Factory()
            .Create(Values(("workspace", workspace), ("integration", jira.Id), ("parent", null)));
        var subtask = JiraIssue.Factory()
            .Create(Values(("workspace", workspace), ("integration", jira.Id), ("parent", issue.Id)));
        var profile = JiraProfile.Factory().Create(Values(("workspace", workspace), ("integration", jira.Id)));
        var pullRequest = PullRequest.Factory().Create(Values(("workspace", workspace), ("integration", bitbucket.Id)));
        var task = TaskModel.Factory()
            .Create(Values(("workspace", workspace), ("sprint", sprint.Id), ("jira_issue", subtask.Id)));
        var history = History.Factory()
            .Create(Values(("workspace", workspace), ("user", user), ("task", task.Id), ("parent", null)));
        var accessKey = AccessKey.Factory().Create(Values(("workspace", workspace)));
        var parentLine = History.Factory()
            .Create(Values(("workspace", workspace), ("user", user), ("task", null), ("parent", null)));
        var childLine = History.Factory()
            .Create(Values(("workspace", workspace), ("parent", parentLine.Id), ("task", null), ("user", null)));
        var flow = Flow.Factory().Create(Values(("workspace", workspace), ("user", user)));
        var secret = new FlowSecret
        {
            Workspace = workspace,
            Flow = flow.Id,
            User = user,
            Name = "token",
            Value = "x",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        }.Save();
        var item = AgendaItem.Factory().Create(Values(("workspace", workspace), ("created_by", user)));
        var diagram = new Diagram
        {
            Workspace = workspace,
            Title = "Invoices",
            Content = "{}",
            Version = 1,
            CreatedBy = user,
            UpdatedBy = user,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        }.Save();
        var diagramVersion = new DiagramVersion
        {
            Diagram = diagram.Id,
            Version = 1,
            Title = "Invoices",
            Content = "{}",
            User = user,
            CreatedAt = DateTime.UtcNow,
        }.Save();

        return
        [
            Of(sprint),
            Of(SprintLink.Factory().Create(Values(("sprint", sprint.Id)))),
            Of(jira),
            Of(subtask),
            Of(profile),
            Of(JiraIssueProfile.Factory().Create(Values(("jira_issue", subtask.Id), ("jira_profile", profile.Id)))),
            Of(pullRequest),
            Of(PullRequestApprovals.Factory().Create(Values(("pull_request", pullRequest.Id)))),
            Of(task),
            Of(history),
            Of(childLine),
            Of(flow),
            Of(secret),
            Of(FlowRun.Factory().Create(Values(("flow", flow.Id), ("history", null)))),
            Of(EventDelivery.Factory().Create(Values(("history", history.Id), ("access_key", accessKey.Id)))),
            Of(accessKey),
            Of(ConfigDownload.Factory().Create(Values(("access_key", accessKey.Id)))),
            Of(ApiToken.Factory().Create(Values(("workspace", workspace), ("user", user), ("flow", null)))),
            Of(QuickAction.Factory().Create(Values(("workspace", workspace)))),
            Of(PushSubscription.Factory().Create(Values(("workspace", workspace), ("user", user)))),
            Of(item),
            Of(diagram),
            Of(diagramVersion),
            Of(
                new SprintDiagram
                {
                    Sprint = sprint.Id,
                    Diagram = diagram.Id,
                    CreatedAt = DateTime.UtcNow,
                }.Save()),
            Of(AgendaItemParticipant.Factory().Create(Values(("item", item.Id), ("user", user)))),
            Of(AgendaItemException.Factory().Create(Values(("item", item.Id)))),
            Of(ApiToken.Factory().Create(Values(("workspace", workspace), ("user", user), ("flow", flow.Id)))),
        ];
    }


    static (string, Func<Task<bool>>) Of<TModel>(TModel model) where TModel : Model<TModel>, IModelDescriptor, new() =>
        ($"{typeof(TModel).Name} #{model.Get("id")}", async () => await Model<TModel>.Select()
            .Where("id", model.Get("id"))
            .CountAsync() > 0);


    [Fact]
    public async Task TheAuthorDeletesAWorkspaceAndEverythingItHolds()
    {
        var bob = await CreateUser("bob@tower.test");
        var alice = await LoginAs("alice@tower.test");
        var kept = WorkspaceOf(alice).Id;
        var doomed = (await PostJson("/api/workspaces", new { name = "Doomed" })).AssertCreated()
            .Json()
            .GetProperty("id")
            .GetInt64();
        await new WorkspaceMember
        {
            Workspace = doomed,
            User = bob.Id,
        }.SaveAsync();
        (await PutJson("/api/workspaces/current", new { workspace = doomed })).AssertOk();

        var deleted = Fill(doomed, alice.Id);
        var untouched = Fill(kept, alice.Id);

        var root = (await PostJson("/api/docs/pages", new { title = "Guides" })).AssertCreated()
            .Json()
            .GetProperty("id")
            .GetInt64();
        (await PostJson(
            "/api/docs/pages",
            new
            {
                title = "Setup",
                parent = root,
            })).AssertCreated();
        var image = (await PostJson(
                "/api/docs/images",
                new
                {
                    name = "schema.png",
                    content = Png,
                })).AssertCreated()
            .Json()
            .GetProperty("id")
            .GetInt64();
        var imageFile = (await DocImage.FindAsync(image))!.File;
        (await Send(
            new Request(
                "PUT",
                $"/api/workspaces/{doomed}/icon",
                rawBody: Convert.FromBase64String(Png),
                cookies: Cookies))).AssertOk();
        var iconFile = (await Workspace.FindAsync(doomed))!.Icon!;

        (await Delete($"/api/workspaces/{doomed}")).AssertNoContent();

        Assert.Null(await Workspace.FindAsync(doomed));
        Assert.False(
            await WorkspaceMember.ExistsWhereAsync(new Dictionary<string, object?> { ["workspace"] = doomed }));
        Assert.Equal(
            0,
            await DocPage.Select()
                .Where("workspace", doomed)
                .CountAsync());
        Assert.Equal(
            0,
            await DocPageVersion.Select()
                .Where("page", root)
                .CountAsync());
        Assert.Null(await DocImage.FindAsync(image));
        Assert.False(Storage.Child("DocImages").IsFile(imageFile));
        Assert.False(Storage.Child("WorkspaceIcons").IsFile(iconFile));
        foreach (var (model, exists) in deleted)
            Assert.False(await exists(), $"{model} survived the deletion");
        foreach (var (model, exists) in untouched)
            Assert.True(await exists(), $"{model} of another workspace was deleted");

        Assert.Equal(
            kept,
            (await Get("/api/workspaces/current")).AssertOk()
            .Json()
            .GetProperty("id")
            .GetInt64());
        Assert.Equal(
            [kept],
            (await Get("/api/workspaces")).AssertOk()
            .Json()
            .EnumerateArray()
            .Select(workspace => workspace.GetProperty("id").GetInt64()));
    }


    [Fact]
    public async Task OnlyTheAuthorDeletesAWorkspace()
    {
        var alice = await CreateUser("alice@tower.test");
        var shared = await Inject<App.Domain.Workspaces.WorkspaceService>().Create(alice.Id, "Shared");
        var bob = await LoginAs("bob@tower.test");
        await new WorkspaceMember
        {
            Workspace = shared.Id,
            User = bob.Id,
        }.SaveAsync();

        (await Delete($"/api/workspaces/{shared.Id}")).AssertForbidden();
        (await Delete($"/api/workspaces/{WorkspaceOf(alice).Id}")).AssertNotFound();
        Assert.NotNull(await Workspace.FindAsync(shared.Id));
    }
}
