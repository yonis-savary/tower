using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using App.Domain.Flows;
using App.Domain.Flows.Nodes;
using App.Models;
using App.Queues;
using Cube.Testing;
using Cube.Web.Http;
using Cube.Web.Routing;
using Tests.Support;

namespace Tests.Controllers;

public sealed class FlowSecretTest : TowerTestCase
{
    const string Token = "s3cr3t-t0ken";


    static object Edge(string source, string sourcePin, string target, string targetPin) =>
        new
        {
            source,
            source_pin = sourcePin,
            target,
            target_pin = targetPin,
        };


    static object CallingGraph(string secret, string url = "https://api.example.com/deploy?token={secret}") =>
        new
        {
            nodes = new object[]
            {
                new
                {
                    id = "start",
                    type = "event.received",
                    inputs = new { pattern = "deploy.asked" },
                },
                new
                {
                    id = "call",
                    type = "action.http",
                    inputs = new
                    {
                        secret,
                        url,
                        headers = new { Authorization = "Bearer {secret}" },
                        body = new { echo = "{payload.text}" },
                    },
                },
                new
                {
                    id = "debug",
                    type = "value.debug",
                },
                new
                {
                    id = "notify",
                    type = "action.notify",
                },
            },
            edges = new object[]
            {
                Edge("start", "then", "call", "exec"), Edge("call", "then", "notify", "exec"),
                Edge("call", "response", "debug", "value"), Edge("debug", "value", "notify", "message"),
            },
        };


    static object HookGraph(string secret) =>
        new
        {
            nodes = new object[]
            {
                new
                {
                    id = "start",
                    type = "webhook.received",
                    inputs = new { secret },
                },
                new
                {
                    id = "emit",
                    type = "action.emit",
                    inputs = new { type = "hook.called" },
                },
            },
            edges = new object[] { Edge("start", "then", "emit", "exec") },
        };


    async Task<JsonElement> CreateFlow(object graph, bool isPrivate = false, string name = "Secrets") =>
        (await PostJson(
            "/api/flows",
            new
            {
                name,
                graph = JsonSerializer.Serialize(graph),
                @private = isPrivate,
            })).AssertCreated()
        .Json();


    async Task<JsonElement> CreateSecret(string name, string value, JsonElement? flow = null) =>
        (await PostJson(
            flow is { } owner ? $"/api/flows/{Id(owner)}/secrets" : await WorkspaceSecrets(),
            new
            {
                name,
                value,
            })).AssertCreated()
        .Json();


    async Task<string> WorkspaceSecrets() =>
        $"/api/workspaces/{(await Get("/api/workspaces/current")).AssertOk().Json().GetProperty("id").GetInt64()}/secrets";


    async Task Trigger(string type, object payload) =>
        (await PostJson(
            "/api/events",
            new
            {
                type,
                payload = JsonSerializer.Serialize(payload),
            })).AssertNoContent();


    static async Task ProcessQueue()
    {
        var queue = Inject<FlowQueue>();
        while (await queue.ProcessNext())
        {
        }
    }


    async Task<JsonElement> LastRun(JsonElement flow) =>
        (await Get($"/api/flows/{Id(flow)}/runs")).AssertOk().Json()[0];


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


    Task<ResponseAssert> CallHook(JsonElement flow, string body, Dictionary<string, string>? headers = null) =>
        Send(
            new Request(
                "POST",
                $"/api/flow-hooks/{HookKeyOf(flow)}",
                headers: new Dictionary<string, string>(headers ?? []) { ["Content-Type"] = "application/json" },
                body: body));


    static string HookKeyOf(JsonElement flow) =>
        JsonDocument.Parse(flow.GetProperty("graph").GetString()!)
            .RootElement.GetProperty("nodes")[0]
            .GetProperty("inputs")
            .GetProperty("key")
            .GetString()!;


    static long Id(JsonElement element) => element.GetProperty("id").GetInt64();


    static string Messages(JsonElement run) =>
        string.Join(
            "\n",
            run.GetProperty("steps")
                .EnumerateArray()
                .Select(step => step.GetProperty("message").GetString() + step.GetProperty("error").GetString()));


    [Fact]
    public async Task ASecretIsStoredEncryptedAndNeverGivenBack()
    {
        await LoginAs();
        var created = await CreateSecret("api_token", Token);

        Assert.False(created.TryGetProperty("value", out _));
        Assert.Equal("ada@tower.test", created.GetProperty("author").GetString());
        Assert.DoesNotContain(Token, FlowSecret.Find(Id(created))!.Value);
        var listed = (await Get(await WorkspaceSecrets())).AssertOk().Json();
        Assert.Equal(
            "api_token",
            Assert.Single(listed.EnumerateArray())
                .GetProperty("name")
                .GetString());
        Assert.DoesNotContain(Token, listed.GetRawText());

        (await PostJson(
            await WorkspaceSecrets(),
            new
            {
                name = "api_token",
                value = "other",
            })).AssertUnprocessableContent();
        (await PostJson(
            await WorkspaceSecrets(),
            new
            {
                name = "with space",
                value = "other",
            })).AssertUnprocessableContent();
    }


    [Fact]
    public async Task OnlyTheAuthorOfASecretChangesIt()
    {
        var workspace = await SharedWorkspace();
        var secret = await CreateSecret("api_token", Token);

        await SwitchTo("bob@tower.test", workspace);
        Assert.Single(
            (await Get(await WorkspaceSecrets())).AssertOk()
            .Json()
            .EnumerateArray());
        (await PutJson(
            $"/api/flow-secrets/{Id(secret)}",
            new
            {
                name = "stolen",
                value = "x",
            })).AssertForbidden();
        (await Delete($"/api/flow-secrets/{Id(secret)}")).AssertForbidden();

        await SwitchTo("ada@tower.test", workspace);
        (await PutJson($"/api/flow-secrets/{Id(secret)}", new { name = "deploy_token" })).AssertOk();
        Assert.Equal(
            "deploy_token",
            (await Get(await WorkspaceSecrets())).AssertOk()
            .Json()[0]
            .GetProperty("name")
            .GetString());
        Assert.Equal(Token, Cube.Security.Encryption.Decrypt(FlowSecret.Find(Id(secret))!.Value));
        (await Delete($"/api/flow-secrets/{Id(secret)}")).AssertNoContent();
        Assert.Empty(
            (await Get(await WorkspaceSecrets())).AssertOk()
            .Json()
            .EnumerateArray());
    }


    [Fact]
    public async Task TheSecretsOfAnotherWorkspaceOfTheUserAreManagedWithoutSwitching()
    {
        var workspace = await SharedWorkspace();
        var other = (await PostJson("/api/workspaces", new { name = "Perso" })).AssertCreated()
            .Json()
            .GetProperty("id")
            .GetInt64();

        var secret = (await PostJson(
                $"/api/workspaces/{other}/secrets",
                new
                {
                    name = "api_token",
                    value = Token,
                })).AssertCreated()
            .Json();
        Assert.Single(
            (await Get($"/api/workspaces/{other}/secrets")).AssertOk()
            .Json()
            .EnumerateArray());
        Assert.Empty(
            (await Get($"/api/workspaces/{workspace}/secrets")).AssertOk()
            .Json()
            .EnumerateArray());
        (await PutJson($"/api/flow-secrets/{Id(secret)}", new { name = "deploy_token" })).AssertOk();

        await SwitchTo("bob@tower.test", workspace);
        (await Get($"/api/workspaces/{other}/secrets")).AssertNotFound();
        (await PostJson(
            $"/api/workspaces/{other}/secrets",
            new
            {
                name = "x",
                value = "x",
            })).AssertNotFound();
        (await Delete($"/api/flow-secrets/{Id(secret)}")).AssertNotFound();
    }


    [Fact]
    public async Task AnHttpCallGetsItsSecretAndTheRunNeverShowsIt()
    {
        Request? received = null;
        MockHttp<FlowHttpFetcher>(
            Route.Post(
                "/deploy",
                (Request request) =>
                {
                    received = request;
                    return Response.Json(new { echoed = Token });
                }));
        await LoginAs();
        await CreateSecret("api_token", Token);
        var flow = await CreateFlow(CallingGraph("api_token"));

        await Trigger("deploy.asked", new { text = "go" });
        await ProcessQueue();

        Assert.Equal($"Bearer {Token}", received!.GetHeader("Authorization"));
        Assert.Equal(Token, received.Query["token"]?.ToString());
        var run = await LastRun(flow);
        Assert.Equal("succeeded", run.GetProperty("status").GetString());
        Assert.DoesNotContain(Token, run.GetRawText());
        Assert.Contains(FlowExecution.Masked, Messages(run));
    }


    [Fact]
    public async Task AFlowSecretWinsOverAWorkspaceSecretOfTheSameName()
    {
        Request? received = null;
        MockHttp<FlowHttpFetcher>(
            Route.Post(
                "/deploy",
                (Request request) =>
                {
                    received = request;
                    return Response.Json(new { });
                }));
        await LoginAs();
        await CreateSecret("api_token", "of-the-workspace");
        var flow = await CreateFlow(CallingGraph("api_token"));
        await CreateSecret("api_token", "of-the-flow", flow);

        await Trigger("deploy.asked", new { });
        await ProcessQueue();

        Assert.Equal("Bearer of-the-flow", received!.GetHeader("Authorization"));
        Assert.Single(
            (await Get($"/api/flows/{Id(flow)}/secrets")).AssertOk()
            .Json()
            .EnumerateArray());
    }


    [Fact]
    public async Task APayloadCannotAskForTheSecret()
    {
        Request? received = null;
        MockHttp<FlowHttpFetcher>(
            Route.Post(
                "/deploy",
                (Request request) =>
                {
                    received = request;
                    return Response.Json(new { });
                }));
        await LoginAs();
        await CreateSecret("api_token", Token);
        await CreateFlow(CallingGraph("api_token"));

        await Trigger("deploy.asked", new { text = "{secret}" });
        await ProcessQueue();

        Assert.Equal("{\"echo\":\"{secret}\"}", received!.Body);
    }


    [Fact]
    public async Task ABlockNamingAMissingSecretFails()
    {
        await LoginAs();
        var flow = await CreateFlow(CallingGraph("nowhere"));

        await Trigger("deploy.asked", new { });
        await ProcessQueue();

        var run = await LastRun(flow);
        Assert.Equal("failed", run.GetProperty("status").GetString());
        Assert.Equal(
            "the secret \"nowhere\" does not exist",
            run.GetProperty("steps")[1]
                .GetProperty("error")
                .GetString());
    }


    [Fact]
    public async Task AWebhookWithASecretWantsItOrASignature()
    {
        await LoginAs();
        await CreateSecret("hook_secret", Token);
        var flow = await CreateFlow(HookGraph("hook_secret"));
        var body = """{"ok":true}""";
        var signature = "sha256=" + Convert.ToHexStringLower(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(Token), Encoding.UTF8.GetBytes(body)));

        (await CallHook(flow, body)).AssertUnauthorized();
        (await CallHook(flow, body, new() { [FlowHookProof.HeaderSecret] = "wrong" })).AssertUnauthorized();
        (await CallHook(flow, body, new() { [FlowHookProof.HeaderSecret] = Token })).AssertStatus(StatusCode.Accepted);
        (await CallHook(flow, body, new() { ["X-Hub-Signature-256"] = signature })).AssertStatus(StatusCode.Accepted);
    }


    [Fact]
    public async Task AWebhookWhoseSecretIsGoneRefusesEveryCall()
    {
        await LoginAs();
        var flow = await CreateFlow(HookGraph("deleted_secret"));

        (await CallHook(flow, "{}", new() { [FlowHookProof.HeaderSecret] = "" })).AssertUnauthorized();
    }


    [Fact]
    public async Task APrivateFlowIsSeenByItsAuthorAlone()
    {
        var workspace = await SharedWorkspace();
        var linesBefore = History.Select().Count();
        var flow = await CreateFlow(CallingGraph(""), isPrivate: true, name: "Mine");
        await CreateSecret("mine", Token, flow);
        Assert.Equal(linesBefore, History.Select().Count());
        Assert.True(flow.GetProperty("private").GetBoolean());

        await SwitchTo("bob@tower.test", workspace);
        Assert.Empty(
            (await Get("/api/flows")).AssertOk()
            .Json()
            .EnumerateArray());
        (await Get($"/api/flows/{Id(flow)}")).AssertNotFound();
        (await Get($"/api/flows/{Id(flow)}/secrets")).AssertNotFound();
    }


    [Fact]
    public async Task OnlyTheAuthorOfAFlowMakesItPrivate()
    {
        var workspace = await SharedWorkspace();
        var flow = await CreateFlow(CallingGraph(""), name: "Shared");

        await SwitchTo("bob@tower.test", workspace);
        var graph = flow.GetProperty("graph").GetString();
        (await PutJson(
            $"/api/flows/{Id(flow)}",
            new
            {
                name = "Shared",
                graph,
                @private = true,
            })).AssertForbidden();
        (await PutJson(
            $"/api/flows/{Id(flow)}",
            new
            {
                name = "Renamed",
                graph,
            })).AssertOk();

        await SwitchTo("ada@tower.test", workspace);
        (await PutJson(
            $"/api/flows/{Id(flow)}",
            new
            {
                name = "Renamed",
                graph,
                @private = true,
            })).AssertOk();
    }
}
