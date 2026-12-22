using System.Text;
using System.Text.Json;
using App.Domain.Flows;
using App.Models;
using Cube.Testing;
using Tests.Support;

namespace Tests.Controllers;

public sealed class FlowSharingTest : TowerTestCase
{
    static readonly object HookGraph = new
    {
        nodes = new object[]
        {
            new
            {
                id = "start",
                type = "webhook.received",
                inputs = new { secret = "deploy_token" },
            },
            new
            {
                id = "notify",
                type = "action.notify",
                inputs = new { title = "Deploy asked" },
            },
        },
        edges = new object[]
        {
            new
            {
                source = "start",
                source_pin = "then",
                target = "notify",
                target_pin = "exec",
            },
        },
    };


    async Task<JsonElement> CreateFlow(string name = "Deploys") =>
        (await PostJson(
            "/api/flows",
            new
            {
                name,
                graph = JsonSerializer.Serialize(HookGraph),
            })).AssertCreated()
        .Json();


    static long Id(JsonElement element) => element.GetProperty("id").GetInt64();


    static JsonElement GraphOf(JsonElement flow) =>
        JsonDocument.Parse(flow.GetProperty("graph").GetString()!).RootElement;


    static string HookKeyOf(JsonElement flow) =>
        GraphOf(flow)
            .GetProperty("nodes")[0]
            .GetProperty("inputs")
            .GetProperty("key")
            .GetString()!;


    async Task<string> ExportCode(JsonElement flow) =>
        (await Get($"/api/flows/{Id(flow)}/export")).AssertOk()
        .Json()
        .GetProperty("code")
        .GetString()!;


    static string Encode(object document) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(document)));


    [Fact]
    public async Task ACopyIsPausedWithItsOwnHookAndWithoutTheSecretsOfItsSource()
    {
        await LoginAs();
        var source = await CreateFlow();
        (await PostJson(
            $"/api/flows/{Id(source)}/secrets",
            new
            {
                name = "deploy_token",
                value = "s3cr3t",
            })).AssertCreated();

        var copy = (await PostJson($"/api/flows/{Id(source)}/duplicate", new { })).AssertCreated().Json();

        Assert.Equal("Deploys (copy)", copy.GetProperty("name").GetString());
        Assert.False(copy.GetProperty("enabled").GetBoolean());
        Assert.NotEqual(HookKeyOf(source), HookKeyOf(copy));
        Assert.Equal(
            "deploy_token",
            GraphOf(copy)
                .GetProperty("nodes")[0]
                .GetProperty("inputs")
                .GetProperty("secret")
                .GetString());
        Assert.Equal(
            0,
            (await Get($"/api/flows/{Id(copy)}/secrets")).AssertOk()
            .Json()
            .GetArrayLength());
        Assert.Equal(
            1,
            (await Get($"/api/flows/{Id(source)}/secrets")).AssertOk()
            .Json()
            .GetArrayLength());
        Assert.Equal(2, await FlowHook.Select().CountAsync());
    }


    [Fact]
    public async Task ACopyTakesTheNameItIsGiven()
    {
        await LoginAs();
        var source = await CreateFlow(new string('d', FlowService.MaxNameLength));

        var copy = (await PostJson($"/api/flows/{Id(source)}/duplicate", new { name = "Staging deploys" }))
            .AssertCreated()
            .Json();
        var cut = (await PostJson($"/api/flows/{Id(source)}/duplicate", new { })).AssertCreated().Json();

        Assert.Equal("Staging deploys", copy.GetProperty("name").GetString());
        Assert.Equal(FlowService.MaxNameLength, cut.GetProperty("name").GetString()!.Length);
        Assert.EndsWith(" (copy)", cut.GetProperty("name").GetString());
    }


    [Fact]
    public async Task OnlyAVisibleFlowIsDuplicatedOrExported()
    {
        await LoginAs();
        var source = (await PostJson(
                "/api/flows",
                new
                {
                    name = "Mine",
                    graph = JsonSerializer.Serialize(HookGraph),
                    @private = true,
                })).AssertCreated()
            .Json();

        await LoginAs("bob@tower.test");
        (await PostJson($"/api/flows/{Id(source)}/duplicate", new { })).AssertNotFound();
        (await Get($"/api/flows/{Id(source)}/export")).AssertNotFound();
    }


    [Fact]
    public async Task AnExportedFlowIsImportedPausedInAnotherWorkspaceWithAHookOfItsOwn()
    {
        await LoginAs();
        var source = await CreateFlow();
        var code = await ExportCode(source);
        Assert.DoesNotContain(HookKeyOf(source), Encoding.UTF8.GetString(Convert.FromBase64String(code)));

        var bob = await LoginAs("bob@tower.test");
        var imported = (await PostJson("/api/flows/import", new { code })).AssertCreated().Json();

        Assert.Equal("Deploys", imported.GetProperty("name").GetString());
        Assert.False(imported.GetProperty("enabled").GetBoolean());
        Assert.False(imported.GetProperty("private").GetBoolean());
        Assert.Equal(64, HookKeyOf(imported).Length);
        Assert.NotEqual(HookKeyOf(source), HookKeyOf(imported));
        Assert.Equal(WorkspaceOf(bob).Id, (await Flow.FindAsync(Id(imported)))!.Workspace);
    }


    [Fact]
    public async Task AnImportTakesTheNameItIsGivenAndToleratesLineBreaks()
    {
        await LoginAs();
        var code = await ExportCode(await CreateFlow());
        var wrapped = string.Join('\n', code.Chunk(76).Select(line => new string(line)));

        var imported = (await PostJson(
                "/api/flows/import",
                new
                {
                    code = wrapped,
                    name = "Shared deploys",
                })).AssertCreated()
            .Json();

        Assert.Equal("Shared deploys", imported.GetProperty("name").GetString());
    }


    [Fact]
    public async Task ACodeTowerDidNotWriteIsRefused()
    {
        await LoginAs();

        (await PostJson("/api/flows/import", new { code = "not base64 !" })).AssertUnprocessableContent()
            .AssertJson(new { error = "code is not a flow exported by Tower" });
        (await PostJson("/api/flows/import", new { code = Convert.ToBase64String("{"u8.ToArray()) }))
            .AssertUnprocessableContent();
        (await PostJson(
            "/api/flows/import",
            new
            {
                code = Encode(
                    new
                    {
                        tower_flow = 2,
                        name = "Later",
                        graph = HookGraph,
                    }),
            })).AssertUnprocessableContent();
        (await PostJson(
            "/api/flows/import",
            new
            {
                code = Encode(
                    new
                    {
                        tower_flow = 1,
                        name = "",
                        graph = HookGraph,
                    }),
            })).AssertUnprocessableContent();
        Assert.Equal(0, await Flow.Select().CountAsync());
    }


    [Fact]
    public async Task AnImportedGraphIsCheckedLikeAnyOther()
    {
        await LoginAs();
        var graph = new
        {
            nodes = new object[]
            {
                new
                {
                    id = "n1",
                    type = "action.mail",
                },
            },
            edges = Array.Empty<object>(),
        };

        var refused = (await PostJson(
                "/api/flows/import",
                new
                {
                    code = Encode(
                        new
                        {
                            tower_flow = 1,
                            name = "Mail",
                            graph,
                        }),
                })).AssertUnprocessableContent()
            .Json();

        Assert.Contains("action.mail", refused.GetProperty("error").GetString());
    }


    [Fact]
    public async Task NeitherACopyNorAnImportPassesTheFlowLimit()
    {
        var user = await LoginAs();
        var source = await CreateFlow();
        var code = await ExportCode(source);
        for (var index = 1; index < FlowService.MaxFlows; index++)
            await new Flow
            {
                Workspace = WorkspaceOf(user).Id,
                User = user.Id,
                Enabled = false,
                Private = false,
                Name = $"Flow {index}",
                Graph = """{"nodes":[],"edges":[]}""",
                Listen = new List<object?>(),
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
            }.SaveAsync();

        (await PostJson($"/api/flows/{Id(source)}/duplicate", new { })).AssertUnprocessableContent();
        (await PostJson("/api/flows/import", new { code })).AssertUnprocessableContent();
    }
}
