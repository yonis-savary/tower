using System.Text.Json;
using App.Configuration;
using App.Domain.Events;
using App.Domain.Histories;
using App.Domain.LiveHandlers;
using App.Domain.Webhooks;
using App.Models;
using App.Queues;
using App.Sandbox;
using Cube.Core;
using Cube.Env.Configuration;
using Cube.Testing;
using Cube.Web.Http;
using Cube.Web.Routing;
using Tests.Support;

namespace Tests.Controllers;

public sealed class LiveHandlerTest : TowerTestCase
{
    const string Python = "from tower import tower\nprint(tower.message['event'])\n";

    // What the sandbox received, and what it answers next: by default, a success printing the event
    readonly List<JsonElement> sandboxCalls = [];
    readonly Queue<Func<JsonElement, Response>> sandboxAnswers = [];

    public LiveHandlerTest()
    {
        MockHttp<SandboxFetcher>(Route.Post("/runs", (Request request) =>
        {
            var body = JsonDocument.Parse(request.Body).RootElement.Clone();
            sandboxCalls.Add(body);
            return sandboxAnswers.TryDequeue(out var answer)
                ? answer(body)
                : Succeeded(body.GetProperty("event").GetProperty("event").GetString() + "\n");
        }));
        ConfigureSandbox(enabled: true);
    }

    // The configuration is shared by the tests: each one gets its own copy
    static void ConfigureSandbox(bool enabled) =>
        Scope.Current.Provide(Configuration.FromSource(new TowerConfiguration())
            .Add(enabled ? new SandboxConfiguration("sandbox-test-token") : new SandboxConfiguration()));

    static Response Succeeded(string stdout = "", object[]? next = null) =>
        Response.Json(new { status = "succeeded", exit_code = 0, stdout, stderr = "", truncated = false, duration_ms = 42, next = next ?? [] });

    void Answer(Response response) => sandboxAnswers.Enqueue(_ => response);

    async Task<JsonElement> CreateHandler(
        string name = "Pipelines",
        string language = "python",
        string source = Python,
        string[]? listen = null,
        bool enabled = true) =>
        (await PostJson("/api/live-handlers", new { name, language, source, config = new { repository = "api" }, listen = listen ?? ["pr.*"], enabled })).AssertCreated().Json();

    async Task Trigger(string type, object? payload = null) =>
        (await PostJson("/api/events", new { type, payload = JsonSerializer.Serialize(payload ?? new { }) })).AssertNoContent();

    static async Task ProcessQueue()
    {
        var queue = Inject<LiveHandlerQueue>();
        while (await queue.ProcessNext())
        {
        }
    }

    static async Task<List<History>> HandlerEvents() =>
        [.. await History.Select().Where("origin", HistoryService.OriginLiveHandler).Order("id", "ASC").FetchAsync()];

    async Task LogOut() => (await Post("/api/auth/logout")).AssertNoContent();

    static long IdOf(JsonElement element) => element.GetProperty("id").GetInt64();

    IReadOnlyList<string?> CalledNames => [.. sandboxCalls.Select(call => call.GetProperty("event").GetProperty("handler").GetProperty("name").GetString())];

    [Fact]
    public async Task RoutesRequireAuthentication()
    {
        (await Get("/api/live-handlers")).AssertUnauthorized();
        (await PostJson("/api/live-handlers", new { })).AssertUnauthorized();
        (await PostJson("/api/live-handlers/1/runs", new { type = "pr.opened" })).AssertUnauthorized();
    }

    [Fact]
    public async Task EveryVersionIsKept()
    {
        await LoginAs();
        var created = await CreateHandler();
        Assert.Equal(1, created.GetProperty("version").GetInt64());
        Assert.Equal("api", created.GetProperty("config").GetProperty("repository").GetString());
        Assert.True(created.GetProperty("enabled").GetBoolean());
        var id = IdOf(created);

        var updated = (await PutJson($"/api/live-handlers/{id}", new { source = "print('v2')\n" })).AssertOk().Json();
        Assert.Equal(2, updated.GetProperty("version").GetInt64());
        // The fields left out are kept
        Assert.Equal("Pipelines", updated.GetProperty("name").GetString());

        var paused = (await PutJson($"/api/live-handlers/{id}", new { enabled = false })).AssertOk().Json();
        Assert.False(paused.GetProperty("enabled").GetBoolean());
        // Pausing makes no version
        Assert.Equal(2, paused.GetProperty("version").GetInt64());

        var versions = (await Get($"/api/live-handlers/{id}/versions")).AssertOk().Json();
        Assert.Equal([2L, 1L], versions.EnumerateArray().Select(version => version.GetProperty("version").GetInt64()));
        Assert.Equal("user", versions[0].GetProperty("origin").GetString());
        Assert.Equal(Python, (await Get($"/api/live-handlers/{id}/versions/1")).AssertOk().Json().GetProperty("source").GetString());

        var restored = (await PostJson($"/api/live-handlers/{id}/versions/1/restore")).AssertOk().Json();
        Assert.Equal(3, restored.GetProperty("version").GetInt64());
        Assert.Equal(Python, restored.GetProperty("source").GetString());

        var types = (await History.Select().Where("type", "live_handler.%", "LIKE").Order("id", "ASC").FetchAsync()).Select(line => line.Type);
        Assert.Equal(["live_handler.created", "live_handler.updated", "live_handler.disabled", "live_handler.updated", "live_handler.restored"], types);

        (await Delete($"/api/live-handlers/{id}")).AssertNoContent();
        (await Get($"/api/live-handlers/{id}")).AssertNotFound();
        (await Get("/api/live-handlers/999/versions/1")).AssertNotFound();
    }

    [Fact]
    public async Task AnInvalidHandlerIsRefused()
    {
        await LoginAs();
        (await PostJson("/api/live-handlers", new { name = "X", language = "ruby", source = "puts 1", listen = new[] { "*" } })).AssertUnprocessableContent();
        (await PostJson("/api/live-handlers", new { name = "X", language = "python", source = "print(1)", listen = Array.Empty<string>() })).AssertUnprocessableContent();
        (await PostJson("/api/live-handlers", new { name = "X", language = "python", source = "print(1)", listen = new[] { "*" }, config = new[] { 1, 2 } })).AssertUnprocessableContent();

        async Task<string> RefusedJson(string source) =>
            (await PostJson("/api/live-handlers", new { name = "X", language = "json", source, listen = new[] { "*" } })).AssertUnprocessableContent().Json().GetProperty("error").GetString()!;

        Assert.Contains("not valid JSON", await RefusedJson("""{"deploy.*": """));
        Assert.Contains("unknown keys exec", await RefusedJson("""{"deploy.*": {"exec": "ls"}}"""));
        Assert.Contains("quote left open", await RefusedJson("""{"deploy.*": "echo \"open"}"""));
        Assert.Contains("next event", await RefusedJson("""{"deploy.*": {"run": "true", "next": {"type": "Not A Type"}}}"""));

        var valid = await CreateHandler(language: "json", source: """{"deploy.*": {"run": ["echo {payload.branch}"], "response": {"branch": "{stdout}"}, "next": {"type": "deploy.done"}}}""");
        Assert.Equal("json", valid.GetProperty("language").GetString());

        var python = await CreateHandler(name: "Script");
        (await PutJson($"/api/live-handlers/{IdOf(python)}", new { language = "json" })).AssertUnprocessableContent();
    }

    [Fact]
    public async Task HandlersArePersonal()
    {
        var alice = await LoginAs("alice@tower.test");
        var handler = IdOf(await CreateHandler());
        var workspace = WorkspaceOf(alice).Id;
        var bob = await CreateUser("bob@tower.test");
        (await PostJson($"/api/workspaces/{workspace}/members", new { email = bob.Email })).AssertOk();
        await LogOut();

        await LoginAs("bob@tower.test");
        (await PutJson("/api/workspaces/current", new { workspace })).AssertOk();
        Assert.Equal(0, (await Get("/api/live-handlers")).AssertOk().Json().GetArrayLength());
        (await Get($"/api/live-handlers/{handler}")).AssertNotFound();
        (await PutJson($"/api/live-handlers/{handler}", new { enabled = false })).AssertNotFound();
        (await PostJson($"/api/live-handlers/{handler}/runs", new { type = "pr.opened" })).AssertNotFound();
        await LogOut();

        await LoginAs("alice@tower.test");
        (await Delete($"/api/workspaces/{workspace}/members/{bob.Id}")).AssertNoContent();
        // Removing another member keeps the handlers of the user
        Assert.NotNull(await LiveHandler.FindAsync(handler));
    }

    [Fact]
    public async Task AnEventRunsTheListeningHandlersInTheirOrder()
    {
        await LoginAs();
        var first = IdOf(await CreateHandler("First"));
        var second = IdOf(await CreateHandler("Second", listen: ["pr.pipeline.*"]));
        await CreateHandler("Other events", listen: ["task.*"]);
        await CreateHandler("Paused", enabled: false);
        (await PutJson("/api/live-handlers/order", new { handlers = new[] { second, first, first + 2, first + 3 } })).AssertOk();

        await Trigger("pr.pipeline.failed", new { branch = "main" });
        await ProcessQueue();

        Assert.Equal(["Second", "First"], CalledNames);
        var call = sandboxCalls[1];
        Assert.Equal("python", call.GetProperty("language").GetString());
        Assert.Equal(Python, call.GetProperty("source").GetString());
        Assert.Matches(@"^u\d+-w\d+$", call.GetProperty("pair").GetString());
        var message = call.GetProperty("event");
        Assert.Equal("pr.pipeline.failed", message.GetProperty("event").GetString());
        Assert.Equal("""{"branch":"main"}""", message.GetProperty("payload").GetRawText());
        Assert.Equal("""{"repository":"api"}""", message.GetProperty("config").GetRawText());
        Assert.False(message.GetProperty("manual").GetBoolean());
        Assert.StartsWith("tower_", call.GetProperty("tower_token").GetString());
        // The token of a run dies with it
        Assert.Equal(0, await ApiToken.Select().Where("live_handler", null, "<>").CountAsync());

        var runs = (await Get($"/api/live-handlers/{first}/runs")).AssertOk().Json();
        Assert.Equal(1, runs.GetArrayLength());
        Assert.Equal("succeeded", runs[0].GetProperty("status").GetString());
        Assert.Equal("pr.pipeline.failed\n", runs[0].GetProperty("output_preview").GetString());
        Assert.Equal("succeeded", (await Get("/api/live-handlers")).AssertOk().Json()[1].GetProperty("last_run").GetProperty("status").GetString());

        (await PutJson("/api/live-handlers/order", new { handlers = new[] { first } })).AssertUnprocessableContent();
    }

    [Fact]
    public async Task NextEventsAreTriggeredWithTheirGuards()
    {
        await LoginAs();
        var handler = IdOf(await CreateHandler(listen: ["report.*", "step.*"]));
        Answer(Succeeded("", [
            new { type = "report.ready", payload = new { count = 2 } },
            new { type = "report.asked" },
            new { type = "Not a type" },
        ]));

        await Trigger("report.asked");
        await Inject<LiveHandlerQueue>().ProcessNext();

        // The same type and an invalid type are ignored
        var line = Assert.Single(await HandlerEvents());
        var details = JsonDocument.Parse(line.Details).RootElement;
        Assert.Equal("report.ready", details.GetProperty("event").GetString());
        Assert.Equal("""{"count":2}""", details.GetProperty("payload").GetRawText());
        Assert.Equal("Pipelines", details.GetProperty("handler").GetString());
        await ProcessQueue();

        for (var i = 0; i < 20; i++)
            sandboxAnswers.Enqueue(body => Succeeded("", [new { type = $"step.{int.Parse(body.GetProperty("event").GetProperty("event").GetString()![5..]) + 1}" }]));
        await Trigger("step.0");
        await ProcessQueue();

        var steps = (await HandlerEvents()).Where(found => JsonDocument.Parse(found.Details).RootElement.GetProperty("event").GetString()!.StartsWith("step."));
        Assert.Equal(EventService.MaxLiveHandlerChain, steps.Count());

        var runs = (await Get($"/api/live-handlers/{handler}/runs")).AssertOk().Json();
        var page = (await Get($"/api/live-handlers/{handler}/runs", new Dictionary<string, object?> { ["status"] = "succeeded", ["before"] = IdOf(runs[1]) })).AssertOk().Json();
        Assert.Equal(runs.EnumerateArray().Skip(2).Select(IdOf), page.EnumerateArray().Select(IdOf));
    }

    [Fact]
    public async Task OnlyABeaconEmittingToTheWorkspaceRunsTheHandlers()
    {
        await LoginAs();
        await CreateHandler(listen: ["probe.*"]);
        object[] webhooks = [new { name = "Probe", events = new[] { "probe.hit" } }];
        var closed = (await PostJson("/api/beacons", new { name = "Closed", hours = 1, webhooks })).AssertCreated().Json();
        var emitting = (await PostJson("/api/beacons", new { name = "Emitting", hours = 1, webhooks, emit_to_workspace = true })).AssertCreated().Json();

        foreach (var beacon in new[] { closed, emitting })
        {
            var webhook = beacon.GetProperty("webhooks")[0];
            (await Send(new Request("POST", webhook.GetProperty("path").GetString()!, headers: new Dictionary<string, string>
            {
                ["Content-Type"] = "application/json",
                [WebhookService.HeaderSecret] = webhook.GetProperty("secret").GetString()!,
            }, body: $$"""{"from":"{{beacon.GetProperty("beacon").GetProperty("name").GetString()}}"}"""))).AssertNoContent();
        }
        await ProcessQueue();

        Assert.Equal(["""{"from":"Emitting"}"""], sandboxCalls.Select(call => call.GetProperty("event").GetProperty("payload").GetRawText()));
    }

    [Fact]
    public async Task AManualRunReportsItsNextEventsWithoutSendingThem()
    {
        await LoginAs();
        var handler = IdOf(await CreateHandler(enabled: false));
        Answer(Succeeded("done", [new { type = "report.ready" }]));

        var run = (await PostJson($"/api/live-handlers/{handler}/runs", new { type = "task.created", payload = new { title = "Fix" } })).AssertCreated().Json();
        Assert.True(run.GetProperty("manual").GetBoolean());
        Assert.Equal("done", run.GetProperty("output").GetString());
        Assert.Equal("""[{"type":"report.ready"}]""", run.GetProperty("next").GetRawText());
        // The next events of a manual run are only reported
        Assert.Empty(await HandlerEvents());
        Assert.Equal("""{"title":"Fix"}""", sandboxCalls[0].GetProperty("event").GetProperty("payload").GetRawText());
        Assert.True(sandboxCalls[0].GetProperty("event").GetProperty("manual").GetBoolean());
        Assert.Equal(run.GetRawText(), (await Get($"/api/live-handlers/{handler}/runs/{IdOf(run)}")).AssertOk().Json().GetRawText());

        Answer(Response.Json(new { error = "pair \"u1-w1\" already has a run in progress" }, 429));
        (await PostJson($"/api/live-handlers/{handler}/runs", new { type = "task.created" })).AssertConflict();

        Answer(Response.Json(new { status = "timeout", exit_code = 137, stdout = "", stderr = "", truncated = false, duration_ms = 60000, next = Array.Empty<object>() }));
        Assert.Equal("timeout", (await PostJson($"/api/live-handlers/{handler}/runs", new { type = "task.created" })).AssertCreated().Json().GetProperty("status").GetString());
    }

    [Fact]
    public async Task ABusySandboxRetriesOnlyTheHandlersThatDidNotRun()
    {
        await LoginAs();
        await CreateHandler("First");
        await CreateHandler("Second");
        Answer(Succeeded());
        Answer(Response.Json(new { error = "pair \"u1-w1\" already has a run in progress" }, 429));

        await Trigger("pr.opened");
        var queue = Inject<LiveHandlerQueue>();
        await queue.ProcessNext();
        // The retry waits without holding the worker
        Assert.False(await queue.ProcessNext());
        await Task.Delay(TimeSpan.FromSeconds(1.1), TestContext.Current.CancellationToken);
        await ProcessQueue();

        Assert.Equal(["First", "Second", "Second"], CalledNames);
        Assert.Equal(["succeeded", "succeeded"], (await LiveHandlerRun.Select().Order("id", "ASC").FetchAsync()).Select(run => run.Status));
    }

    [Fact]
    public async Task TheLastAttemptRecordsTheSandboxAsUnavailable()
    {
        await LoginAs();
        await CreateHandler();
        await Trigger("pr.opened");
        await Inject<LiveHandlerQueue>().FlushAsync();
        var line = (await History.FindWhereAsync(new Dictionary<string, object?> { ["type"] = EventService.HistoryType }))!;
        Answer(Response.Json(new { error = "every slot is taken" }, 503));

        await Inject<LiveHandlerRunner>().Deliver(new QueuedEvent(line.Workspace, line.Id, "pr.opened", "{}"), giveUpWhenBusy: true);

        Assert.Equal("unavailable", (await LiveHandlerRun.FindWhereAsync(new Dictionary<string, object?> { ["history"] = line.Id }))!.Status);
    }

    [Fact]
    public async Task NothingRunsWithoutTheSandbox()
    {
        await LoginAs();
        var handler = IdOf(await CreateHandler());
        Assert.True((await Get("/api/live-handlers/sandbox")).AssertOk().Json().GetProperty("enabled").GetBoolean());

        ConfigureSandbox(enabled: false);
        Assert.False((await Get("/api/live-handlers/sandbox")).AssertOk().Json().GetProperty("enabled").GetBoolean());
        await Trigger("pr.opened");
        await ProcessQueue();
        Assert.Empty(sandboxCalls);

        var run = (await PostJson($"/api/live-handlers/{handler}/runs", new { type = "pr.opened" })).AssertCreated().Json();
        Assert.Equal("unavailable", run.GetProperty("status").GetString());
        Assert.Contains("SANDBOX_TOKEN", run.GetProperty("errors").GetString());
    }

    [Fact]
    public async Task ARemovedMemberLosesTheirHandlers()
    {
        var alice = await LoginAs("alice@tower.test");
        var workspace = WorkspaceOf(alice).Id;
        var bob = await CreateUser("bob@tower.test");
        (await PostJson($"/api/workspaces/{workspace}/members", new { email = bob.Email })).AssertOk();
        await LogOut();

        await LoginAs("bob@tower.test");
        (await PutJson("/api/workspaces/current", new { workspace })).AssertOk();
        var handler = IdOf(await CreateHandler());
        (await PostJson($"/api/live-handlers/{handler}/runs", new { type = "pr.opened" })).AssertCreated();
        await LogOut();

        await LoginAs("alice@tower.test");
        (await Delete($"/api/workspaces/{workspace}/members/{bob.Id}")).AssertNoContent();
        Assert.Null(await LiveHandler.FindAsync(handler));
    }

    [Fact]
    public async Task TheNextEventsOfJsonHandlersAreSuggested()
    {
        await LoginAs();
        await CreateHandler(language: "json", source: """{"deploy.*": {"run": "true", "next": [{"type": "deploy.checked"}, {"type": "{event}.done"}]}}""");

        var suggestions = (await Get("/api/events/suggestions")).AssertOk().Json();

        Assert.Contains(suggestions.EnumerateArray(), suggestion => suggestion.GetRawText().Contains("deploy.checked") && suggestion.GetRawText().Contains("live_handler"));
        Assert.DoesNotContain(suggestions.EnumerateArray(), suggestion => suggestion.GetRawText().Contains("{event}.done"));
    }
}
