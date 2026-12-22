using System.Text.Json;
using App.Configuration;
using App.Domain.Flows;
using App.Domain.Flows.Nodes;
using App.Domain.Histories;
using App.Infrastructure.Sandbox;
using App.Infrastructure.Security;
using App.Models;
using App.Queues;
using Cube.Core;
using Cube.Env.Configuration;
using Cube.Testing;
using Cube.Web.Http;
using Cube.Web.Routing;
using Tests.Support;

namespace Tests.Controllers;

public sealed class FlowBlocksTest : TowerTestCase
{
    static object Edge(string source, string sourcePin, string target, string targetPin) =>
        new
        {
            source,
            source_pin = sourcePin,
            target,
            target_pin = targetPin,
        };


    // `start` is the trigger, `action` the node it runs
    static object Graph(object start, object action, params object[] extra) =>
        new
        {
            nodes = new[] { start, action }.Concat(extra).ToArray(),
            edges = new object[] { Edge("start", "then", "action", "exec") },
        };


    async Task<JsonElement> CreateFlow(object graph) =>
        (await PostJson(
            "/api/flows",
            new
            {
                name = "Blocks",
                graph = JsonSerializer.Serialize(graph),
            })).AssertCreated()
        .Json();


    static async Task ProcessQueue()
    {
        var queue = Inject<FlowQueue>();
        while (await queue.ProcessNext())
        {
        }
    }


    static async Task<List<JsonElement>> FlowEvents() =>
    [
        .. (await History.Select()
            .Where("origin", HistoryService.OriginFlow)
            .Order("id", "ASC")
            .FetchAsync()).Select(line => JsonDocument.Parse(line.Details).RootElement)
    ];


    async Task<JsonElement> LastRun(JsonElement flow) =>
        (await Get($"/api/flows/{flow.GetProperty("id").GetInt64()}/runs")).AssertOk().Json()[0];


    static string HookKeyOf(JsonElement flow) =>
        JsonDocument.Parse(flow.GetProperty("graph").GetString()!)
            .RootElement.GetProperty("nodes")[0]
            .GetProperty("inputs")
            .GetProperty("key")
            .GetString()!;


    [Fact]
    public async Task AWebhookStartsItsFlowWithTheBodyAsPayload()
    {
        await LoginAs();
        var flow = await CreateFlow(
            Graph(
                new
                {
                    id = "start",
                    type = "webhook.received",
                },
                new
                {
                    id = "action",
                    type = "action.emit",
                    inputs = new
                    {
                        type = "hook.called",
                        payload = new { who = "{payload.who}" },
                    },
                }));
        var key = HookKeyOf(flow);

        (await PostJson($"/api/flow-hooks/{key}", new { who = "ada" })).AssertStatus(StatusCode.Accepted);
        await ProcessQueue();

        var emitted = Assert.Single(await FlowEvents());
        Assert.Equal("hook.called", emitted.GetProperty("event").GetString());
        Assert.Equal(
            "ada",
            emitted.GetProperty("payload")
                .GetProperty("who")
                .GetString());
    }


    [Fact]
    public async Task AWebhookTakesThePayloadOfAForgeUpToOneMebibyte()
    {
        await LoginAs();
        var flow = await CreateFlow(
            Graph(
                new
                {
                    id = "start",
                    type = "webhook.received",
                },
                new
                {
                    id = "action",
                    type = "action.emit",
                    inputs = new
                    {
                        type = "hook.called",
                        payload = new { title = "{payload.pull_request.title}" },
                    },
                }));
        var key = HookKeyOf(flow);
        var pullRequest = new
        {
            title = "Hotfix",
            body = new string('b', 200_000),
        };

        (await PostJson(
            $"/api/flow-hooks/{key}",
            new
            {
                action = "opened",
                pull_request = pullRequest,
            })).AssertStatus(StatusCode.Accepted);
        (await PostJson($"/api/flow-hooks/{key}", new { body = new string('b', WebhookReceived.MaxPayloadBytes) }))
            .AssertUnprocessableContent();
        await ProcessQueue();

        var emitted = Assert.Single(await FlowEvents());
        Assert.Equal(
            "Hotfix",
            emitted.GetProperty("payload")
                .GetProperty("title")
                .GetString());
    }


    [Fact]
    public async Task ARunKeepsTheStartOfALongValue()
    {
        await LoginAs();
        var flow = await CreateFlow(
            new
            {
                nodes = new object[]
                {
                    new
                    {
                        id = "start",
                        type = "webhook.received",
                    },
                    new
                    {
                        id = "action",
                        type = "action.notify",
                    },
                    new
                    {
                        id = "body",
                        type = "value.field",
                        inputs = new { path = "body" },
                    },
                    new
                    {
                        id = "debug",
                        type = "value.debug",
                    },
                },
                edges = new object[]
                {
                    Edge("start", "then", "action", "exec"), Edge("body", "value", "debug", "value"),
                    Edge("debug", "value", "action", "message"),
                },
            });

        (await PostJson($"/api/flow-hooks/{HookKeyOf(flow)}", new { body = new string('b', 100_000) })).AssertStatus(
            StatusCode.Accepted);
        await ProcessQueue();

        var debug = (await LastRun(flow)).GetProperty("steps")
            .EnumerateArray()
            .First(step => step.GetProperty("node").GetString() == "debug");
        Assert.Equal(FlowExecution.MaxStepTextLength + 1, debug.GetProperty("message").GetString()!.Length);
    }


    [Fact]
    public async Task AWebhookCalledByGetReadsTheQueryString()
    {
        await LoginAs();
        var flow = await CreateFlow(
            Graph(
                new
                {
                    id = "start",
                    type = "webhook.received",
                },
                new
                {
                    id = "action",
                    type = "action.emit",
                    inputs = new
                    {
                        type = "hook.called",
                        payload = new
                        {
                            title = "{payload.title}",
                            message = "{payload.message}",
                        },
                    },
                }));

        (await Get($"/api/flow-hooks/{HookKeyOf(flow)}?title=Hello&message=Goodbye")).AssertStatus(StatusCode.Accepted);
        await ProcessQueue();

        var payload = Assert.Single(await FlowEvents()).GetProperty("payload");
        Assert.Equal("Hello", payload.GetProperty("title").GetString());
        Assert.Equal("Goodbye", payload.GetProperty("message").GetString());
    }


    [Fact]
    public async Task AJsonBodyWinsOverTheQueryString()
    {
        await LoginAs();
        var flow = await CreateFlow(
            Graph(
                new
                {
                    id = "start",
                    type = "webhook.received",
                },
                new
                {
                    id = "action",
                    type = "action.emit",
                    inputs = new
                    {
                        type = "hook.called",
                        payload = new
                        {
                            title = "{payload.title}",
                            from = "{payload.from}",
                        },
                    },
                }));

        (await PostJson($"/api/flow-hooks/{HookKeyOf(flow)}?title=Query&from=query", new { title = "Body" }))
            .AssertStatus(StatusCode.Accepted);
        await ProcessQueue();

        var payload = Assert.Single(await FlowEvents()).GetProperty("payload");
        Assert.Equal("Body", payload.GetProperty("title").GetString());
        Assert.Equal("query", payload.GetProperty("from").GetString());
    }


    [Fact]
    public async Task AWebhookKeepsItsKeyAndACopiedOneGetsAnother()
    {
        await LoginAs();
        var flow = await CreateFlow(
            Graph(
                new
                {
                    id = "start",
                    type = "webhook.received",
                },
                new
                {
                    id = "action",
                    type = "action.notify",
                }));
        var key = HookKeyOf(flow);
        var copy = new
        {
            nodes = new object[]
            {
                new
                {
                    id = "start",
                    type = "webhook.received",
                    inputs = new { key },
                },
                new
                {
                    id = "copy",
                    type = "webhook.received",
                    inputs = new { key },
                },
            },
            edges = Array.Empty<object>(),
        };

        var saved = (await PutJson(
                $"/api/flows/{flow.GetProperty("id").GetInt64()}",
                new
                {
                    name = "Blocks",
                    graph = JsonSerializer.Serialize(copy),
                })).AssertOk()
            .Json();
        var nodes = JsonDocument.Parse(saved.GetProperty("graph").GetString()!).RootElement.GetProperty("nodes");

        Assert.Equal(
            key,
            nodes[0]
                .GetProperty("inputs")
                .GetProperty("key")
                .GetString());
        Assert.NotEqual(
            key,
            nodes[1]
                .GetProperty("inputs")
                .GetProperty("key")
                .GetString());
    }


    [Fact]
    public async Task AnUnknownOrPausedHookIsNotFound()
    {
        await LoginAs();
        var flow = await CreateFlow(
            Graph(
                new
                {
                    id = "start",
                    type = "webhook.received",
                },
                new
                {
                    id = "action",
                    type = "action.notify",
                }));
        (await PutJson(
            $"/api/flows/{flow.GetProperty("id").GetInt64()}",
            new
            {
                name = "Blocks",
                graph = flow.GetProperty("graph").GetString(),
                enabled = false,
            })).AssertOk();

        (await PostJson($"/api/flow-hooks/{HookKeyOf(flow)}", new { })).AssertNotFound();
        (await PostJson($"/api/flow-hooks/{new string('0', 64)}", new { })).AssertNotFound();
    }


    [Fact]
    public async Task AScheduleIsDueOnItsInterval()
    {
        await LoginAs();
        await CreateFlow(
            Graph(
                new
                {
                    id = "start",
                    type = "schedule.tick",
                    inputs = new
                    {
                        every = 15,
                        unit = "minutes",
                    },
                },
                new
                {
                    id = "action",
                    type = "action.notify",
                    inputs = new { title = "tick {payload.at}" },
                }));
        var runner = Inject<FlowRunner>();

        Assert.Single(await runner.DueSchedules(new DateTime(2026, 12, 7, 9, 45, 0, DateTimeKind.Utc)));
        Assert.Empty(await runner.DueSchedules(new DateTime(2026, 12, 7, 9, 46, 0, DateTimeKind.Utc)));
    }


    [Fact]
    public async Task AScheduleRunsItsFlowWithoutSendingAnEvent()
    {
        await LoginAs();
        var flow = await CreateFlow(
            Graph(
                new
                {
                    id = "start",
                    type = "schedule.tick",
                    inputs = new
                    {
                        every = 1,
                        unit = "hours",
                    },
                },
                new
                {
                    id = "action",
                    type = "action.notify",
                    inputs = new { title = "tick" },
                }));
        var queue = Inject<FlowQueue>();
        foreach (var signal in await Inject<FlowRunner>()
                     .DueSchedules(new DateTime(2026, 12, 7, 9, 0, 0, DateTimeKind.Utc)))
            await queue.PushAsync(signal);

        await ProcessQueue();

        var run = await LastRun(flow);
        Assert.Equal("schedule", run.GetProperty("event").GetString());
        Assert.Equal(
            "notified \"tick\"",
            run.GetProperty("steps")[1]
                .GetProperty("message")
                .GetString());
        Assert.Equal(
            0,
            await History.Select()
                .Where("type", "event.triggered")
                .CountAsync());
    }


    [Fact]
    public async Task AnIntervalOfNothingIsRefused()
    {
        await LoginAs();
        var graph = Graph(
            new
            {
                id = "start",
                type = "schedule.tick",
                inputs = new { every = 0 },
            },
            new
            {
                id = "action",
                type = "action.notify",
            });

        (await PostJson(
            "/api/flows",
            new
            {
                name = "Blocks",
                graph = JsonSerializer.Serialize(graph),
            })).AssertUnprocessableContent();
    }


    [Fact]
    public async Task AnExternalWebhookSendsItsBodyAndReadsTheAnswer()
    {
        JsonElement? received = null;
        MockHttp<FlowHttpFetcher>(
            Route.Post(
                "/deploy",
                (Request request) =>
                {
                    received = JsonDocument.Parse(request.Body).RootElement.Clone();
                    return Response.Json(new { queued = 3 });
                }));
        await LoginAs();
        var flow = await CreateFlow(
            WithEdges(
                Graph(
                    new
                    {
                        id = "start",
                        type = "event.received",
                        inputs = new { pattern = "pr.merged" },
                    },
                    new
                    {
                        id = "action",
                        type = "action.http",
                        inputs = new
                        {
                            url = "https://ci.example.com/deploy",
                            body = new { branch = "{payload.branch}" },
                        },
                    },
                    new
                    {
                        id = "count",
                        type = "value.field",
                        inputs = new { path = "queued" },
                    },
                    new
                    {
                        id = "debug",
                        type = "value.debug",
                    },
                    new
                    {
                        id = "log",
                        type = "action.notify",
                    }),
                Edge("action", "then", "log", "exec"),
                Edge("action", "json", "count", "source"),
                Edge("count", "value", "debug", "value"),
                Edge("debug", "value", "log", "message")));

        (await PostJson(
            "/api/events",
            new
            {
                type = "pr.merged",
                payload = JsonSerializer.Serialize(new { branch = "main" }),
            })).AssertNoContent();
        await ProcessQueue();

        Assert.Equal("main", received!.Value.GetProperty("branch").GetString());
        var run = await LastRun(flow);
        Assert.Equal(
            ["start", "action", "debug", "log"],
            run.GetProperty("steps")
                .EnumerateArray()
                .Select(step => step.GetProperty("node").GetString()));
        Assert.Equal(
            "3",
            run.GetProperty("steps")[2]
                .GetProperty("message")
                .GetString());
    }


    [Fact]
    public async Task AFailingAnswerTakesTheFailedExec()
    {
        MockHttp<FlowHttpFetcher>(
            Route.Post(
                "/deploy",
                (Request request) => Response.Json(new { error = "no" }, StatusCode.InternalServerError)));
        await LoginAs();
        var graph = WithEdges(
            Graph(
                new
                {
                    id = "start",
                    type = "event.received",
                    inputs = new { pattern = "pr.merged" },
                },
                new
                {
                    id = "action",
                    type = "action.http",
                    inputs = new { url = "https://ci.example.com/deploy" },
                },
                new
                {
                    id = "log",
                    type = "action.notify",
                    inputs = new { title = "deploy refused" },
                }),
            Edge("action", "failed", "log", "exec"));
        var flow = await CreateFlow(graph);

        (await PostJson(
            "/api/events",
            new
            {
                type = "pr.merged",
                payload = "{}",
            })).AssertNoContent();
        await ProcessQueue();

        var run = await LastRun(flow);
        Assert.Equal(
            "failed",
            run.GetProperty("steps")[1]
                .GetProperty("next")
                .GetString());
        Assert.Equal(
            "notified \"deploy refused\"",
            run.GetProperty("steps")[2]
                .GetProperty("message")
                .GetString());
    }


    [Fact]
    public async Task AScriptRunsInTheSandboxAndItsEventsAreEmitted()
    {
        JsonElement? sent = null;
        ApiToken? tokenDuringTheRun = null;
        MockHttp<SandboxFetcher>(
            Route.Post(
                "/runs",
                (Request request) =>
                {
                    sent = JsonDocument.Parse(request.Body).RootElement.Clone();
                    tokenDuringTheRun = Inject<ApiTokenService>()
                        .Authenticate(sent.Value.GetProperty("tower_token").GetString()!)
                        .GetAwaiter()
                        .GetResult();
                    return Response.Json(
                        new
                        {
                            status = "succeeded",
                            exit_code = 0,
                            stdout = "{\"ok\": true}\n",
                            stderr = "",
                            truncated = false,
                            duration_ms = 12,
                            next = new[]
                            {
                                new
                                {
                                    type = "script.done",
                                    payload = new { from = "script" },
                                },
                            },
                        });
                }));
        Scope.Current.Provide(
            Configuration.FromSource(new TowerConfiguration()).Add(new SandboxConfiguration("sandbox-test-token")));
        await LoginAs();
        var flow = await CreateFlow(
            Graph(
                new
                {
                    id = "start",
                    type = "event.received",
                    inputs = new { pattern = "pr.opened" },
                },
                new
                {
                    id = "action",
                    type = "action.script",
                    inputs = new
                    {
                        source = "print('hi')",
                        input = new { title = "{payload.title}" },
                    },
                }));

        (await PostJson(
            "/api/events",
            new
            {
                type = "pr.opened",
                payload = JsonSerializer.Serialize(new { title = "Dark mode" }),
            })).AssertNoContent();
        await ProcessQueue();

        Assert.Equal("print('hi')", sent!.Value.GetProperty("source").GetString());
        Assert.Equal(
            "Dark mode",
            sent.Value.GetProperty("event")
                .GetProperty("input")
                .GetProperty("title")
                .GetString());
        Assert.Equal(
            "script.done",
            Assert.Single(await FlowEvents())
                .GetProperty("event")
                .GetString());
        Assert.Equal("succeeded", (await LastRun(flow)).GetProperty("status").GetString());
        Assert.Equal(ApiTokenService.ScopeRead, tokenDuringTheRun!.Scope);
        Assert.Equal(flow.GetProperty("id").GetInt64(), tokenDuringTheRun.Flow);
        Assert.Equal(
            0,
            await ApiToken.Select()
                .Where("flow", flow.GetProperty("id").GetInt64())
                .CountAsync());
    }


    static object WithEdges(object graph, params object[] edges)
    {
        var document = JsonSerializer.SerializeToNode(graph)!.AsObject();
        foreach (var edge in edges)
            document["edges"]!.AsArray().Add(JsonSerializer.SerializeToNode(edge));
        return document;
    }
}
