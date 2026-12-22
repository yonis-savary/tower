using System.Text;
using System.Text.Json;
using App.Domain.Documentation;
using App.Domain.Histories;
using App.Models;
using Cube.Env;
using Tests.Support;

namespace Tests.Controllers;

public sealed class DocumentationTest : TowerTestCase
{
    const string Png =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";


    async Task<JsonElement> NewPage(string title, string content = "", long? parent = null, string[]? tags = null) =>
        (await PostJson(
            "/api/docs/pages",
            new
            {
                title,
                content,
                parent,
                tags = tags ?? [],
            })).AssertCreated()
        .Json();


    async Task<List<string?>> Titles(string query = "") =>
    [
        .. (await Get($"/api/docs/pages{query}")).AssertOk()
        .Json()
        .EnumerateArray()
        .Select(page => page.GetProperty("title").GetString())
    ];


    async Task<long> SharedWorkspace()
    {
        await CreateUser("bob@tower.test");
        var alice = await LoginAs();
        var workspace = WorkspaceOf(alice).Id;
        (await PostJson($"/api/workspaces/{workspace}/members", new { email = "bob@tower.test" })).AssertOk();
        return workspace;
    }


    async Task SwitchTo(string email, long workspace)
    {
        (await Post("/api/auth/logout")).AssertNoContent();
        await LoginAs(email);
        (await PutJson("/api/workspaces/current", new { workspace })).AssertOk();
    }


    static History LastLine() =>
        History.Select()
            .Order("id", "DESC")
            .First()!;


    static JsonElement DetailsOf(History line) => JsonDocument.Parse(line.Details).RootElement;


    static long Id(JsonElement element) => element.GetProperty("id").GetInt64();


    [Fact]
    public async Task TheRoutesRequireAuthentication()
    {
        (await Get("/api/docs/pages")).AssertUnauthorized();
        (await PostJson("/api/docs/pages", new { title = "Setup" })).AssertUnauthorized();
    }


    [Fact]
    public async Task APageIsCreatedAndRead()
    {
        await LoginAs();
        var created = await NewPage(
            "Setup",
            "# Setup\n\n```bash\nmake dev\n```",
            tags: ["onboarding", " ops ", "onboarding"]);

        Assert.Equal(1, created.GetProperty("version").GetInt64());
        Assert.Equal(
            ["onboarding", "ops"],
            created.GetProperty("tags")
                .EnumerateArray()
                .Select(tag => tag.GetString()));
        Assert.Equal("ada@tower.test", created.GetProperty("updated_by").GetString());

        var read = (await Get($"/api/docs/pages/{Id(created)}")).AssertOk().Json();
        Assert.Equal("# Setup\n\n```bash\nmake dev\n```", read.GetProperty("content").GetString());
        Assert.Equal("doc.page.created", LastLine().Type);
    }


    [Fact]
    public async Task TheListLeavesTheContentOutAndFilters()
    {
        await LoginAs();
        var setup = await NewPage("Setup", "Run make dev", tags: ["onboarding"]);
        await NewPage("Deploy", "Run make deploy", tags: ["ops"]);
        await NewPage("Old", "Forgotten 100%");
        (await PutJson($"/api/docs/pages/{Id(await NewPage("Archived", "Gone"))}", new { archived = true })).AssertOk();

        var list = (await Get("/api/docs/pages")).AssertOk().Json();
        Assert.False(list[0].TryGetProperty("content", out _));
        Assert.Equal(["Deploy", "Old", "Setup"], await Titles());
        Assert.Equal(["Deploy", "Setup"], await Titles("?search=make"));
        // A LIKE wildcard is searched as itself
        Assert.Equal(["Old"], await Titles("?search=%25"));
        Assert.Equal(["Setup"], await Titles("?tag=onboarding"));
        Assert.Equal(["Archived", "Deploy", "Old", "Setup"], await Titles("?include_archived=true"));
        Assert.Equal(Id(setup), Id((await Get("/api/docs/pages?tag=onboarding")).Json()[0]));
    }


    [Fact]
    public async Task PagesStayInTheirWorkspace()
    {
        await LoginAs();
        var page = await NewPage("Private");
        (await Post("/api/auth/logout")).AssertNoContent();

        await LoginAs("bob@tower.test");
        (await Get($"/api/docs/pages/{Id(page)}")).AssertNotFound();
        (await PutJson($"/api/docs/pages/{Id(page)}", new { title = "Mine" })).AssertNotFound();
        (await Get($"/api/docs/pages/{Id(page)}/versions")).AssertNotFound();
        (await PostJson(
            "/api/docs/pages",
            new
            {
                title = "Child",
                parent = Id(page),
            })).AssertUnprocessableContent();
        Assert.Empty(await Titles());
    }


    [Fact]
    public async Task AnUpdateMakesANewVersion()
    {
        await LoginAs();
        var page = await NewPage("Setup", "First");

        var updated = (await PutJson(
                $"/api/docs/pages/{Id(page)}",
                new
                {
                    content = "Second",
                    version = 1,
                })).AssertOk()
            .Json();
        Assert.Equal(2, updated.GetProperty("version").GetInt64());
        Assert.Equal("Setup", updated.GetProperty("title").GetString());

        var versions = (await Get($"/api/docs/pages/{Id(page)}/versions")).AssertOk().Json();
        Assert.Equal([2L, 1L], versions.EnumerateArray().Select(version => version.GetProperty("version").GetInt64()));
        Assert.Equal("ada@tower.test", versions[0].GetProperty("author").GetString());
        Assert.False(versions[0].TryGetProperty("content", out _));

        var first = (await Get($"/api/docs/versions/{Id(versions[1])}")).AssertOk().Json();
        Assert.Equal("First", first.GetProperty("content").GetString());

        // The same values make no version
        (await PutJson(
            $"/api/docs/pages/{Id(page)}",
            new
            {
                content = "Second",
                version = 2,
            })).AssertOk();
        Assert.Equal(2, (await Get($"/api/docs/pages/{Id(page)}/versions")).Json().GetArrayLength());
    }


    [Fact]
    public async Task AStaleVersionIsAConflict()
    {
        await LoginAs();
        var page = await NewPage("Setup", "First");
        (await PutJson(
            $"/api/docs/pages/{Id(page)}",
            new
            {
                content = "Second",
                version = 1,
            })).AssertOk();

        (await PutJson(
            $"/api/docs/pages/{Id(page)}",
            new
            {
                content = "Overwrite",
                version = 1,
            })).AssertConflict();
        Assert.Equal(
            "Second",
            (await Get($"/api/docs/pages/{Id(page)}")).Json()
            .GetProperty("content")
            .GetString());
    }


    [Fact]
    public async Task MovingOrArchivingKeepsTheVersion()
    {
        await LoginAs();
        var parent = await NewPage("Guides");
        var page = await NewPage("Setup");

        var moved = (await PutJson($"/api/docs/pages/{Id(page)}", new { parent = Id(parent) })).AssertOk().Json();
        Assert.Equal(Id(parent), moved.GetProperty("parent").GetInt64());
        Assert.Equal(1, moved.GetProperty("version").GetInt64());
        Assert.Equal(
            "Guides",
            DetailsOf(LastLine())
                .GetProperty("parent")
                .GetString());

        var archived = (await PutJson($"/api/docs/pages/{Id(page)}", new { archived = true })).AssertOk().Json();
        Assert.NotEqual(JsonValueKind.Null, archived.GetProperty("archived_at").ValueKind);
        Assert.Equal(1, archived.GetProperty("version").GetInt64());
        // A left out parent is kept
        Assert.Equal(Id(parent), archived.GetProperty("parent").GetInt64());

        var restored = (await PutJson($"/api/docs/pages/{Id(page)}", new { archived = false })).AssertOk().Json();
        Assert.Equal(JsonValueKind.Null, restored.GetProperty("archived_at").ValueKind);
        Assert.Equal("doc.page.restored", LastLine().Type);
    }


    [Fact]
    public async Task APageCannotBeItsOwnAncestor()
    {
        await LoginAs();
        var root = await NewPage("Root");
        var child = await NewPage("Child", parent: Id(root));

        (await PutJson($"/api/docs/pages/{Id(root)}", new { parent = Id(root) })).AssertUnprocessableContent();
        (await PutJson($"/api/docs/pages/{Id(root)}", new { parent = Id(child) })).AssertUnprocessableContent();
        var top = (await PutJson($"/api/docs/pages/{Id(child)}", new { parent = (long?)null })).AssertOk().Json();
        Assert.Equal(JsonValueKind.Null, top.GetProperty("parent").ValueKind);
    }


    [Fact]
    public async Task EditsReplacePassagesFoundOnce()
    {
        await LoginAs();
        var page = await NewPage("Setup", "Install PHP.\nRun make dev.\nRun make test.");

        var edited = (await PostJson(
                $"/api/docs/pages/{Id(page)}/edits",
                new
                {
                    edits = new[]
                    {
                        new
                        {
                            old_text = "Install PHP.",
                            new_text = "Install Docker.",
                        },
                        new
                        {
                            old_text = "make dev",
                            new_text = "make up",
                        },
                    },
                    version = 1,
                })).AssertOk()
            .Json();
        Assert.Equal("Install Docker.\nRun make up.\nRun make test.", edited.GetProperty("content").GetString());
        Assert.Equal(2, edited.GetProperty("version").GetInt64());

        (await PostJson(
            $"/api/docs/pages/{Id(page)}/edits",
            new
            {
                edits = new[]
                {
                    new
                    {
                        old_text = "Run make",
                        new_text = "Launch",
                    },
                },
            })).AssertUnprocessableContent();
        (await PostJson(
                $"/api/docs/pages/{Id(page)}/edits",
                new
                {
                    edits = new[]
                    {
                        new
                        {
                            old_text = "Install Docker.",
                            new_text = "Nothing",
                        },
                        new
                        {
                            old_text = "missing",
                            new_text = "x",
                        },
                    },
                })).AssertUnprocessableContent()
            .AssertBodyContains("edits.1.old_text");
        (await PostJson($"/api/docs/pages/{Id(page)}/edits", new { edits = Array.Empty<object>() }))
            .AssertUnprocessableContent();
        (await PostJson(
            $"/api/docs/pages/{Id(page)}/edits",
            new
            {
                edits = new[]
                {
                    new
                    {
                        old_text = "Install Docker.",
                        new_text = "x",
                    },
                },
                version = 1,
            })).AssertConflict();
        Assert.Equal(
            edited.GetProperty("content").GetString(),
            (await Get($"/api/docs/pages/{Id(page)}")).Json()
            .GetProperty("content")
            .GetString());
    }


    [Fact]
    public async Task TheContentHasALimit()
    {
        await LoginAs();
        (await PostJson(
            "/api/docs/pages",
            new
            {
                title = "Huge",
                content = new string('a', DocumentationService.MaxContentBytes + 1),
            })).AssertUnprocessableContent();
        // Counted in bytes, as the column holds them
        (await PostJson(
            "/api/docs/pages",
            new
            {
                title = "Huge",
                content = new string('é', DocumentationService.MaxContentBytes / 2 + 1),
            })).AssertUnprocessableContent();

        var page = await NewPage("Almost", new string('a', DocumentationService.MaxContentBytes - 1));
        (await PostJson(
            $"/api/docs/pages/{Id(page)}/edits",
            new
            {
                edits = new[]
                {
                    new
                    {
                        old_text = "aaaa",
                        new_text = "bbbbb",
                    },
                },
            })).AssertUnprocessableContent();
    }


    [Fact]
    public async Task TagsHaveLimits()
    {
        await LoginAs();
        (await PostJson(
            "/api/docs/pages",
            new
            {
                title = "Tagged",
                tags = Enumerable.Range(0, DocumentationService.MaxTags + 1).Select(index => $"tag{index}"),
            })).AssertUnprocessableContent();
        (await PostJson(
            "/api/docs/pages",
            new
            {
                title = "Tagged",
                tags = new[] { new string('t', DocumentationService.MaxTagLength + 1) },
            })).AssertUnprocessableContent();
    }


    [Fact]
    public async Task ImagesAreStoredAndServed()
    {
        await LoginAs();
        var image = (await PostJson(
                "/api/docs/images",
                new
                {
                    name = "schema [v2].png",
                    content = Png,
                })).AssertCreated()
            .Json();

        Assert.Equal($"![schema v2.png](/api/docs/images/{Id(image)})", image.GetProperty("markdown").GetString());
        Assert.Equal("image/png", image.GetProperty("type").GetString());
        var served = (await Get(image.GetProperty("url").GetString()!)).AssertOk()
            .AssertHeader("Content-Type", "image/png");
        Assert.Equal(Convert.FromBase64String(Png), served.Bytes);
        Assert.Contains("immutable", served.Header("Cache-Control"));
        Assert.Contains("sandbox", served.Header("Content-Security-Policy"));
        Assert.True(Storage.Instance.Child("DocImages").IsFile(DocImage.Find(Id(image))!.File));

        (await PostJson(
            "/api/docs/images",
            new
            {
                name = "evil.svg",
                content = Convert.ToBase64String("<svg onload=\"alert(1)\"/>"u8.ToArray()),
            })).AssertUnprocessableContent();
        // A valid signature followed by anything else is not an image
        (await PostJson(
            "/api/docs/images",
            new
            {
                name = "fake.png",
                content = Convert.ToBase64String(
                    [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, .. "<script>"u8]),
            })).AssertUnprocessableContent();
        (await PostJson(
            "/api/docs/images",
            new
            {
                name = "nope.png",
                content = "not base64 !",
            })).AssertUnprocessableContent();
        (await PostJson(
            "/api/docs/images",
            new
            {
                name = "huge.png",
                content = Convert.ToBase64String(
                    [.. Convert.FromBase64String(Png), .. new byte[DocumentationImages.MaxSize]]),
            })).AssertStatus(413);
        var largest = Convert.FromBase64String(Png);
        (await PostJson(
            "/api/docs/images",
            new
            {
                name = "largest.png",
                content = Convert.ToBase64String(
                    [.. largest, .. new byte[DocumentationImages.MaxSize - largest.Length]]),
            })).AssertCreated();
        (await Post("/api/auth/logout")).AssertNoContent();

        await LoginAs("bob@tower.test");
        (await Get(image.GetProperty("url").GetString()!)).AssertNotFound();
    }


    [Theory]
    [InlineData("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7", "image/gif")]
    [InlineData("UklGRiQAAABXRUJQVlA4IBgAAAAwAQCdASoBAAEAAwA0JaQAA3AA/vuUAAA=", "image/webp")]
    [InlineData(
        "/9j/4AAQSkZJRgABAQAAAQABAAD/wAARCAABAAEDASIAAhEBAxEB/8QAFAABAAAAAAAAAAAAAAAAAAAACf/EABQQAQAAAAAAAAAAAAAAAAAAAAD/2gAMAwEAAhEDEQA/AKp//9k=",
        "image/jpeg")]
    [InlineData("/9j/4AAQSkZJRgABAQAAAQABAAD/2Q==", null)]
    [InlineData("R0lGODlhAAAAAA==", null)]
    public void TheTypeOfAnImageIsReadFromItsHeader(string base64, string? type) =>
        Assert.Equal(type, ImageFormat.TypeOf(Convert.FromBase64String(base64)));


    [Fact]
    public async Task ExpiredVersionsArePurgedButTheCurrentOne()
    {
        await LoginAs();
        var page = await NewPage("Setup", "First");
        (await PutJson($"/api/docs/pages/{Id(page)}", new { content = "Second" })).AssertOk();
        Database.Exec("UPDATE doc_page_version SET created_at = '2000-01-01 00:00:00'");

        Inject<DocumentationService>().PurgeExpiredVersions(new HistoryConfiguration());

        Assert.Equal(
            [2L],
            DocPageVersion.Select()
                .Fetch()
                .Select(version => version.Version));
    }


    [Fact]
    public async Task TheAuthorDeletesAPageWithItsSubPages()
    {
        await LoginAs();
        var root = await NewPage("Guides");
        var child = await NewPage("Setup", "First", Id(root));
        await NewPage("Linux", parent: Id(child));
        await NewPage("Kept");
        (await PutJson($"/api/docs/pages/{Id(child)}", new { content = "Second" })).AssertOk();

        (await Delete($"/api/docs/pages/{Id(root)}")).AssertNoContent();

        Assert.Equal(["Kept"], await Titles("?include_archived=true"));
        Assert.Empty(
            DocPageVersion.Select()
                .Where(
                    "page",
                    new List<object?>
                    {
                        Id(root),
                        Id(child),
                    })
                .Fetch());
        var line = LastLine();
        Assert.Equal("doc.page.deleted", line.Type);
        Assert.Equal(
            2,
            DetailsOf(line)
                .GetProperty("sub_pages")
                .GetInt32());
    }


    [Fact]
    public async Task AnotherMemberCannotDeleteAPage()
    {
        var workspace = await SharedWorkspace();
        var page = await NewPage("Mine");
        Assert.Equal(
            User.FindWhere(new Dictionary<string, object?> { ["email"] = "ada@tower.test" })!.Id,
            page.GetProperty("created_by").GetInt64());

        await SwitchTo("bob@tower.test", workspace);
        (await Delete($"/api/docs/pages/{Id(page)}")).AssertForbidden();
        Assert.Equal(["Mine"], await Titles());
    }


    [Fact]
    public async Task MovingAPageUnderOnesOwnDoesNotGiveTheRightToDeleteIt()
    {
        var workspace = await SharedWorkspace();
        var alicesPage = await NewPage("Mine");

        await SwitchTo("bob@tower.test", workspace);
        var bobsPage = await NewPage("Trap");
        (await PutJson($"/api/docs/pages/{Id(alicesPage)}", new { parent = Id(bobsPage) })).AssertOk();
        (await Delete($"/api/docs/pages/{Id(bobsPage)}")).AssertForbidden()
            .AssertBodyContains(Id(alicesPage).ToString());
        Assert.Equal(["Mine", "Trap"], await Titles());

        // The author of the workspace keeps the hand on every page
        await SwitchTo("ada@tower.test", workspace);
        (await Delete($"/api/docs/pages/{Id(bobsPage)}")).AssertNoContent();
        Assert.Empty(await Titles());
    }


    [Fact]
    public async Task TheAuthorOfTheWorkspaceDeletesAnyPage()
    {
        var workspace = await SharedWorkspace();
        await SwitchTo("bob@tower.test", workspace);
        var page = await NewPage("Written by Bob");

        await SwitchTo("ada@tower.test", workspace);
        (await Delete($"/api/docs/pages/{Id(page)}")).AssertNoContent();
        Assert.Empty(await Titles());
    }


    [Fact]
    public async Task ArchivingAPageArchivesItsSubPages()
    {
        await LoginAs();
        var root = await NewPage("Guides");
        var child = await NewPage("Setup", parent: Id(root));
        await NewPage("Linux", parent: Id(child));
        await NewPage("Kept");

        (await PutJson($"/api/docs/pages/{Id(root)}", new { archived = true })).AssertOk();
        Assert.Equal(["Kept"], await Titles());
        Assert.Equal(
            2,
            DetailsOf(LastLine())
                .GetProperty("sub_pages")
                .GetInt32());

        (await PutJson($"/api/docs/pages/{Id(root)}", new { archived = false })).AssertOk();
        Assert.Equal(["Guides", "Kept", "Linux", "Setup"], await Titles());
    }


    [Fact]
    public async Task TheWorkspacePagesAndImagesCanBeDeleted()
    {
        var alice = await LoginAs();
        var root = await NewPage("Guides");
        await NewPage("Setup", parent: Id(root));
        var image = (await PostJson(
                "/api/docs/images",
                new
                {
                    name = "schema.png",
                    content = Png,
                })).AssertCreated()
            .Json();
        var workspace = WorkspaceOf(alice).Id;
        var images = Inject<DocumentationImages>();
        var files = await images.FilesOf(workspace);

        await Database.TransactionAsync(_ => Inject<DocumentationService>().DeleteWorkspacePages(workspace));
        images.DeleteFiles(files);

        Assert.Empty(
            DocPage.Select()
                .Where("workspace", workspace)
                .Fetch());
        Assert.Single(files);
        Assert.False(Storage.Instance.Child("DocImages").IsFile(files[0]));
        Assert.NotNull(DocImage.Find(Id(image)));
    }
}
