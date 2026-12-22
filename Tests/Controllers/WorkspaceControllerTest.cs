using App.Models;
using Cube.Web.Http;
using Tests.Support;

namespace Tests.Controllers;

public sealed class WorkspaceControllerTest : TowerTestCase
{
    static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");


    [Fact]
    public async Task ACreatedWorkspaceIsListedButNotSelected()
    {
        var user = await LoginAs();

        (await PostJson("/api/workspaces", new { name = "  Second  " })).AssertCreated();

        var names = (await Get("/api/workspaces")).AssertOk()
            .Json()
            .EnumerateArray()
            .Select(workspace => workspace.GetProperty("name").GetString());
        Assert.Equal(["Mon workspace", "Second"], names);
        Assert.Equal(
            WorkspaceOf(user).Id,
            (await Get("/api/workspaces/current")).Json()
            .GetProperty("id")
            .GetInt64());
    }


    [Fact]
    public async Task OnlyAWorkspaceOfTheUserCanBeSelected()
    {
        await LoginAs();
        var other = WorkspaceOf(await CreateUser("grace@tower.test"));
        var second = (await PostJson("/api/workspaces", new { name = "Second" })).Json()
            .GetProperty("id")
            .GetInt64();

        (await PutJson("/api/workspaces/current", new { workspace = other.Id })).AssertNotFound();
        (await PutJson("/api/workspaces/current", new { workspace = second })).AssertOk();
        Assert.Equal(
            second,
            (await Get("/api/workspaces/current")).Json()
            .GetProperty("id")
            .GetInt64());
    }


    [Fact]
    public async Task AnUpdateKeepsTheKnownSectionsAndTheReminderWhenNotGiven()
    {
        var workspace = WorkspaceOf(await LoginAs());

        (await PutJson(
            $"/api/workspaces/{workspace.Id}",
            new
            {
                name = "Tower",
                accent_color = "#AABBCC",
                sections = new[] { "agenda", "tasks" },
                agenda_reminder_minutes = 15,
            })).AssertOk();
        var updated = (await PutJson(
                $"/api/workspaces/{workspace.Id}",
                new
                {
                    name = "Tower",
                    accent_color = "#AABBCC",
                })).AssertOk()
            .Json();

        Assert.Equal("#aabbcc", updated.GetProperty("accent_color").GetString());
        Assert.Equal(
            ["tasks", "agenda"],
            updated.GetProperty("sections")
                .EnumerateArray()
                .Select(section => section.GetString()));
        Assert.Equal(15, updated.GetProperty("agenda_reminder_minutes").GetInt64());
        (await PutJson(
            $"/api/workspaces/{workspace.Id}",
            new
            {
                name = "Tower",
                accent_color = (string?)null,
                sections = new[] { "unknown" },
            })).AssertUnprocessableContent();
    }


    [Fact]
    public async Task TheSocketOfTheCurrentWorkspaceIsAPathOfThePage()
    {
        var workspace = WorkspaceOf(await LoginAs());

        (await Get("/api/workspaces/current/socket")).AssertOk()
            .AssertJson(new { path = $"/workspaces/{workspace.Id}/devices" });
    }


    [Fact]
    public async Task AWorkspaceWithoutImageAnswersTheLogoInItsColor()
    {
        var workspace = WorkspaceOf(await LoginAs());

        var icon = (await Get($"/api/workspaces/{workspace.Id}/icon")).AssertOk()
            .AssertHeader("Content-Type", "image/svg+xml");

        Assert.Contains("fill=\"#2190FF\"", icon.Body);
    }


    [Fact]
    public async Task AnUploadedImageBecomesTheIconAndIsPublicByItsFileName()
    {
        var workspace = WorkspaceOf(await LoginAs());

        (await Send(
            new Request(
                "PUT",
                $"/api/workspaces/{workspace.Id}/icon",
                rawBody: [0x89, 0x50, 0x4E, 0x47],
                cookies: Cookies))).AssertUnprocessableContent();
        var updated =
            (await Send(new Request("PUT", $"/api/workspaces/{workspace.Id}/icon", rawBody: Png, cookies: Cookies)))
            .AssertOk()
            .Json();

        Assert.StartsWith(
            $"/api/workspaces/{workspace.Id}/icon?v={workspace.Id}-",
            updated.GetProperty("icon").GetString());
        var file = Workspace.Find(workspace.Id)!.Icon!;
        (await Get($"/api/workspace-icons/{file}")).AssertOk().AssertHeader("Content-Type", "image/png");
        (await Delete($"/api/workspaces/{workspace.Id}/icon")).AssertOk();
        (await Get($"/api/workspace-icons/{file}")).AssertNotFound();
    }


    [Fact]
    public async Task MembersAreAddedByEmailAndTheLastOneStays()
    {
        var workspace = WorkspaceOf(await LoginAs());
        var grace = await CreateUser("grace@tower.test");

        (await PostJson($"/api/workspaces/{workspace.Id}/members", new { email = "nobody@tower.test" }))
            .AssertUnprocessableContent();
        (await PostJson($"/api/workspaces/{workspace.Id}/members", new { email = grace.Email })).AssertOk();
        Assert.Equal(2, (await Get($"/api/workspaces/{workspace.Id}/members")).Json().GetArrayLength());

        (await Delete($"/api/workspaces/{workspace.Id}/members/{grace.Id}")).AssertNoContent();
        (await Delete($"/api/workspaces/{workspace.Id}/members/{workspace.Author}")).AssertConflict();
    }


    [Fact]
    public async Task OnlyTheAuthorDeletesAWorkspaceAndNeverTheirLastOne()
    {
        var workspace = WorkspaceOf(await LoginAs());

        (await Delete($"/api/workspaces/{workspace.Id}")).AssertConflict();
    }
}
