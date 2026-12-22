using System.Text.Json;
using App.Domain.Diagrams;
using App.Domain.Histories;
using App.Models;
using Tests.Support;

namespace Tests.Controllers;

public sealed class DiagramTest : TowerTestCase
{
    const string FeatureContent = """
                                  {
                                    "nodes": [
                                      {"id": "start", "type": "step", "label": "The user sends an invoice"},
                                      {"id": "paid", "type": "decision", "label": "Already paid?"},
                                      {"id": "refused", "type": "result", "expected": "The invoice is refused", "actual": "The invoice is sent twice", "description": "Seen on SCRUM-12"},
                                      {"id": "unknown", "type": "result", "challenge": true},
                                      {"id": "invoice", "type": "class", "label": "Invoice", "abstract": true,
                                        "attributes": [{"name": "number", "type": "string", "visibility": "private"}],
                                        "methods": [{"name": "send", "parameters": "to: Email", "returns": "void", "visibility": "public", "abstract": true}]},
                                      {"id": "sendable", "type": "interface", "label": "Sendable", "methods": [{"name": "send"}]},
                                      {"id": "status", "type": "enum", "label": "Status", "values": ["draft", "sent"]},
                                      {"id": "draft", "type": "initial"},
                                      {"id": "sent", "type": "state", "label": "Sent"}
                                    ],
                                    "edges": [
                                      {"from": "start", "to": "paid"},
                                      {"from": "paid", "to": "refused", "type": "arrow", "label": "yes"},
                                      {"from": "paid", "to": "unknown", "type": "arrow", "label": "no"},
                                      {"from": "invoice", "to": "sendable", "type": "realization"},
                                      {"from": "invoice", "to": "status", "type": "association", "from_cardinality": "*", "to_cardinality": "1"},
                                      {"from": "draft", "to": "sent", "label": "send()"}
                                    ],
                                    "layout": {"start": {"x": 10, "y": 20.5}, "gone": {"x": 0, "y": 0}}
                                  }
                                  """;


    async Task<JsonElement> NewDiagram(string title, string? content = null) =>
        (await PostJson(
            "/api/diagrams",
            content is null
                ? new { title }
                : new
                {
                    title,
                    content,
                })).AssertCreated()
        .Json();


    static JsonElement ContentOf(JsonElement diagram) =>
        JsonDocument.Parse(diagram.GetProperty("content").GetString()!).RootElement;


    static long Id(JsonElement element) => element.GetProperty("id").GetInt64();


    static History LastLine() =>
        History.Select()
            .Order("id", "DESC")
            .First()!;


    async Task<long> SharedWorkspace()
    {
        await CreateUser("bob@tower.test");
        var ada = await LoginAs();
        var workspace = WorkspaceOf(ada).Id;
        (await PostJson($"/api/workspaces/{workspace}/members", new { email = "bob@tower.test" })).AssertOk();
        return workspace;
    }


    async Task SwitchTo(string email, long workspace)
    {
        (await Post("/api/auth/logout")).AssertNoContent();
        await LoginAs(email);
        (await PutJson("/api/workspaces/current", new { workspace })).AssertOk();
    }


    [Fact]
    public async Task TheRoutesRequireAuthentication()
    {
        (await Get("/api/diagrams")).AssertUnauthorized();
        (await PostJson("/api/diagrams", new { title = "Invoices" })).AssertUnauthorized();
    }


    [Fact]
    public async Task ADiagramStartsEmpty()
    {
        await LoginAs();
        var created = await NewDiagram("Invoices");

        Assert.Equal(1, created.GetProperty("version").GetInt64());
        Assert.Equal("""{"nodes":[],"edges":[],"layout":{}}""", created.GetProperty("content").GetString());
        Assert.Equal("ada@tower.test", created.GetProperty("updated_by").GetString());
        Assert.Equal("diagram.created", LastLine().Type);
    }


    [Fact]
    public async Task EveryKindOfBlockMixesInOneDiagram()
    {
        await LoginAs();
        var created = await NewDiagram("Sending an invoice", FeatureContent);

        var content = ContentOf((await Get($"/api/diagrams/{Id(created)}")).AssertOk().Json());
        Assert.Equal(9, content.GetProperty("nodes").GetArrayLength());
        Assert.True(
            content.GetProperty("nodes")[3]
                .GetProperty("challenge")
                .GetBoolean());
        // An edge without type is an arrow
        Assert.Equal(
            "arrow",
            content.GetProperty("edges")[0]
                .GetProperty("type")
                .GetString());
        // The position of a node the diagram does not hold is dropped
        Assert.Equal(
            ["start"],
            content.GetProperty("layout")
                .EnumerateObject()
                .Select(position => position.Name));
    }


    [Theory]
    [InlineData(
        """{"nodes": [{"id": "a", "type": "box", "label": "A"}]}""",
        "nodes.0.type must be one of step, decision")]
    [InlineData("""{"nodes": [{"id": "a", "label": "A"}]}""", "nodes.0.type is required")]
    [InlineData("""{"nodes": [{"id": "a", "type": "step"}]}""", "nodes.0 (step a): label is required for a step")]
    [InlineData(
        """{"nodes": [{"id": "a", "type": "step", "label": "A", "values": ["x"]}]}""",
        "nodes.0 (step a): values is not a known field")]
    [InlineData(
        """{"nodes": [{"id": "r", "type": "result", "challenge": "yes"}]}""",
        "nodes.0 (result r): challenge must be")]
    [InlineData(
        """{"nodes": [{"id": "c", "type": "class", "label": "C", "attributes": [{"name": "n", "visibility": "publik"}]}]}""",
        "nodes.0 (class c): attributes.0.visibility must be one of public, protected, private, package, got publik")]
    [InlineData(
        """{"nodes": [{"id": "a", "type": "step", "label": "A"}, {"id": "a", "type": "step", "label": "B"}]}""",
        "node ids must be unique, a is used 2 times")]
    [InlineData(
        """{"nodes": [{"id": "a", "type": "step", "label": "A"}], "edges": [{"from": "a", "to": "b"}]}""",
        "joins b, a node the diagram does not hold")]
    [InlineData(
        """{"nodes": [{"id": "a", "type": "step", "label": "A"}], "edges": [{"from": "a", "to": "a", "type": "inheritance", "to_cardinality": "1"}]}""",
        "edges.0.to_cardinality is not a known field")]
    [InlineData(
        """{"nodes": [], "layout": {"a": {"x": "left", "y": 0}}}""",
        "layout.a.x must be a number, got a string")]
    [InlineData("""{"nodes": [], "links": []}""", "links is not a known field")]
    [InlineData("""[1, 2]""", "content is not a valid diagram")]
    public async Task AnInvalidContentIsRefusedWithWhatIsWrong(string content, string problem)
    {
        await LoginAs();

        (await PostJson(
                "/api/diagrams",
                new
                {
                    title = "Broken",
                    content,
                })).AssertUnprocessableContent()
            .AssertBodyContains(problem);
        Assert.Equal(0, await Diagram.Select().CountAsync());
    }


    [Fact]
    public async Task TheFormatIsDescribedFromWhatIsChecked()
    {
        await LoginAs();
        var format = (await Get("/api/diagrams/format")).AssertOk().Json();

        var types = format.GetProperty("node_types")
            .EnumerateArray()
            .ToList();
        Assert.Equal(
            DiagramFormat.NodeTypes.Select(type => type.Type),
            types.Select(type => type.GetProperty("type").GetString()));
        Assert.Equal(
            "classes",
            types.Single(type => type.GetProperty("type").GetString() == "enum")
                .GetProperty("section")
                .GetString());
        Assert.Contains(
            "realization",
            format.GetProperty("edge_types")
                .EnumerateArray()
                .Select(type => type.GetProperty("type").GetString()));
    }


    [Fact]
    public async Task AnUpdateMakesANewVersion()
    {
        await LoginAs();
        var diagram = await NewDiagram("Invoices");

        var updated = (await PutJson(
                $"/api/diagrams/{Id(diagram)}",
                new
                {
                    content = FeatureContent,
                    version = 1,
                })).AssertOk()
            .Json();
        Assert.Equal(2, updated.GetProperty("version").GetInt64());
        Assert.Equal("Invoices", updated.GetProperty("title").GetString());

        var versions = (await Get($"/api/diagrams/{Id(diagram)}/versions")).AssertOk().Json();
        Assert.Equal([2L, 1L], versions.EnumerateArray().Select(version => version.GetProperty("version").GetInt64()));
        Assert.Equal("ada@tower.test", versions[0].GetProperty("author").GetString());
        Assert.False(versions[0].TryGetProperty("content", out _));

        var first = (await Get($"/api/diagrams/versions/{Id(versions[1])}")).AssertOk().Json();
        Assert.Equal(
            0,
            ContentOf(first)
                .GetProperty("nodes")
                .GetArrayLength());

        // The same document makes no version
        (await PutJson(
            $"/api/diagrams/{Id(diagram)}",
            new
            {
                content = updated.GetProperty("content").GetString(),
                version = 2,
            })).AssertOk();
        Assert.Equal(2, (await Get($"/api/diagrams/{Id(diagram)}/versions")).Json().GetArrayLength());
        Assert.Equal("diagram.updated", LastLine().Type);
    }


    [Fact]
    public async Task AStaleVersionIsAConflict()
    {
        await LoginAs();
        var diagram = await NewDiagram("Invoices");
        (await PutJson(
            $"/api/diagrams/{Id(diagram)}",
            new
            {
                title = "Billing",
                version = 1,
            })).AssertOk();

        (await PutJson(
            $"/api/diagrams/{Id(diagram)}",
            new
            {
                title = "Overwrite",
                version = 1,
            })).AssertConflict();
        Assert.Equal(
            "Billing",
            (await Get($"/api/diagrams/{Id(diagram)}")).Json()
            .GetProperty("title")
            .GetString());
    }


    [Fact]
    public async Task TheListLeavesTheContentOutAndSearchesTheTitle()
    {
        await LoginAs();
        await NewDiagram("Invoices", FeatureContent);
        await NewDiagram("Accounts");

        var list = (await Get("/api/diagrams")).AssertOk().Json();
        Assert.False(list[0].TryGetProperty("content", out _));
        Assert.Equal(
            ["Accounts", "Invoices"],
            list.EnumerateArray().Select(diagram => diagram.GetProperty("title").GetString()));
        Assert.Equal(
            ["Invoices"],
            (await Get("/api/diagrams?search=voice")).Json()
            .EnumerateArray()
            .Select(diagram => diagram.GetProperty("title").GetString()));
    }


    [Fact]
    public async Task DiagramsStayInTheirWorkspace()
    {
        await LoginAs();
        var diagram = await NewDiagram("Private");
        (await Post("/api/auth/logout")).AssertNoContent();

        await LoginAs("bob@tower.test");
        (await Get($"/api/diagrams/{Id(diagram)}")).AssertNotFound();
        (await PutJson($"/api/diagrams/{Id(diagram)}", new { title = "Mine" })).AssertNotFound();
        (await Get($"/api/diagrams/{Id(diagram)}/versions")).AssertNotFound();
        (await Delete($"/api/diagrams/{Id(diagram)}")).AssertNotFound();
        Assert.Equal(0, (await Get("/api/diagrams")).Json().GetArrayLength());
    }


    [Fact]
    public async Task OnlyItsCreatorOrTheAuthorOfTheWorkspaceDeletesADiagram()
    {
        var workspace = await SharedWorkspace();
        var adas = await NewDiagram("Ada's");

        await SwitchTo("bob@tower.test", workspace);
        (await Delete($"/api/diagrams/{Id(adas)}")).AssertForbidden();
        var bobs = await NewDiagram("Bob's");
        (await PutJson($"/api/diagrams/{Id(bobs)}", new { title = "Bob's, renamed" })).AssertOk();

        await SwitchTo("ada@tower.test", workspace);
        (await Delete($"/api/diagrams/{Id(bobs)}")).AssertNoContent();
        Assert.Equal(
            0,
            await DiagramVersion.Select()
                .Where("diagram", Id(bobs))
                .CountAsync());
        Assert.Equal("diagram.deleted", LastLine().Type);
        Assert.Equal(
            ["Ada's"],
            (await Get("/api/diagrams")).Json()
            .EnumerateArray()
            .Select(diagram => diagram.GetProperty("title").GetString()));
    }


    [Fact]
    public async Task ExpiredVersionsArePurgedButTheCurrentOne()
    {
        await LoginAs();
        var diagram = await NewDiagram("Invoices");
        (await PutJson($"/api/diagrams/{Id(diagram)}", new { title = "Billing" })).AssertOk();
        Database.Exec("UPDATE diagram_version SET created_at = '2000-01-01 00:00:00'");

        Inject<DiagramService>().PurgeExpiredVersions(new HistoryConfiguration());

        Assert.Equal(
            [2L],
            DiagramVersion.Select()
                .Fetch()
                .Select(version => version.Version));
    }
}
