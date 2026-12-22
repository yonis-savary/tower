using System.Text.Json;
using App.Domain.Flows;
using App.Domain.Histories;
using App.Models;
using App.Queues;
using Cube.Testing;
using Tests.Support;

namespace Tests.Controllers;

public sealed class FlowTest : TowerTestCase
{
    // On a pull request whose title contains "hotfix", asks for a deploy carrying its title; logs the others
    static object HotfixGraph(string emitted = "deploy.requested") =>
        new
        {
            nodes = new object[]
            {
                new
                {
                    id = "start",
                    type = "event.received",
                    position = new
                    {
                        x = 0,
                        y = 0,
                    },
                    inputs = new { pattern = "pr.*" },
                },
                new
                {
                    id = "title",
                    type = "value.field",
                    position = new
                    {
                        x = 0,
                        y = 0,
                    },
                    inputs = new { path = "title" },
                },
                new
                {
                    id = "check",
                    type = "value.compare",
                    position = new
                    {
                        x = 0,
                        y = 0,
                    },
                    inputs = new
                    {
                        @operator = "contains",
                        b = "hotfix",
                    },
                },
                new
                {
                    id = "branch",
                    type = "flow.branch",
                    position = new
                    {
                        x = 0,
                        y = 0,
                    },
                    inputs = new { },
                },
                new
                {
                    id = "emit",
                    type = "action.emit",
                    position = new
                    {
                        x = 0,
                        y = 0,
                    },
                    inputs = new
                    {
                        type = emitted,
                        payload = new
                        {
                            title = "{payload.title}",
                            from = "{event}",
                        },
                    },
                },
                new
                {
                    id = "log",
                    type = "action.notify",
                    position = new
                    {
                        x = 0,
                        y = 0,
                    },
                    inputs = new { title = "skipped {payload.title}" },
                },
            },
            edges = new object[]
            {
                Edge("start", "then", "branch", "exec"), Edge("title", "value", "check", "a"),
                Edge("check", "result", "branch", "condition"), Edge("branch", "true", "emit", "exec"),
                Edge("branch", "false", "log", "exec"),
            },
        };


    static object Edge(string source, string sourcePin, string target, string targetPin) =>
        new
        {
            source,
            source_pin = sourcePin,
            target,
            target_pin = targetPin,
        };


    async Task<JsonElement> CreateFlow(object graph, string name = "Hotfixes") =>
        (await PostJson(
            "/api/flows",
            new
            {
                name,
                graph = JsonSerializer.Serialize(graph),
            })).AssertCreated()
        .Json();


    async Task Trigger(string type, object payload) =>
        (await PostJson(
            "/api/events",
            new
            {
                type,
                payload = JsonSerializer.Serialize(payload),
            })).AssertNoContent();


    // Flows answering flows queue new events: the queue runs until it is empty
    static async Task ProcessQueue()
    {
        var queue = Inject<FlowQueue>();
        while (await queue.ProcessNext())
        {
        }
    }


    static async Task<List<History>> FlowEvents() =>
    [
        .. await History.Select()
            .Where("origin", HistoryService.OriginFlow)
            .Order("id", "ASC")
            .FetchAsync()
    ];


    async Task<JsonElement> LastRun(JsonElement flow) =>
        (await Get($"/api/flows/{flow.GetProperty("id").GetInt64()}/runs")).AssertOk().Json()[0];


    static string? DebugMessageOf(JsonElement run) =>
        run.GetProperty("steps")
            .EnumerateArray()
            .Single(step => step.GetProperty("type").GetString() == "value.debug")
            .GetProperty("message")
            .GetString();


    static IReadOnlyList<string?> NodesOf(JsonElement run) =>
    [
        .. run.GetProperty("steps")
            .EnumerateArray()
            .Select(step => step.GetProperty("node").GetString())
    ];


    [Fact]
    public async Task RoutesRequireAuthentication()
    {
        (await Get("/api/flows")).AssertUnauthorized();
        (await Get("/api/flows/catalog")).AssertUnauthorized();
        (await PostJson("/api/flows", new { })).AssertUnauthorized();
    }


    [Fact]
    public async Task TheCatalogDescribesEveryPin()
    {
        await LoginAs();

        var catalog = (await Get("/api/flows/catalog")).AssertOk().Json();
        var branch = catalog.EnumerateArray().Single(type => type.GetProperty("type").GetString() == "flow.branch");

        Assert.Equal("control", branch.GetProperty("category").GetString());
        Assert.Equal(
            ["exec", "condition"],
            branch.GetProperty("inputs")
                .EnumerateArray()
                .Select(pin => pin.GetProperty("name").GetString()));
        Assert.Equal(
            ["true", "false"],
            branch.GetProperty("outputs")
                .EnumerateArray()
                .Select(pin => pin.GetProperty("name").GetString()));
    }


    [Fact]
    public async Task AGraphThatCannotRunIsRefused()
    {
        await LoginAs();
        var unknownNode = new
        {
            nodes = new object[]
            {
                new
                {
                    id = "a",
                    type = "action.mail",
                },
            },
            edges = Array.Empty<object>(),
        };
        var execToData = new
        {
            nodes = new object[]
            {
                new
                {
                    id = "start",
                    type = "event.received",
                    inputs = new { pattern = "*" },
                },
                new
                {
                    id = "log",
                    type = "action.notify",
                },
            },
            edges = new object[] { Edge("start", "then", "log", "message") },
        };

        Assert.Equal(
            "node a has an unknown type, got action.mail",
            (await PostJson(
                "/api/flows",
                new
                {
                    name = "Bad",
                    graph = JsonSerializer.Serialize(unknownNode),
                })).AssertUnprocessableContent()
            .Json()
            .GetProperty("error")
            .GetString());
        Assert.Equal(
            "edge start.then → log.message joins an exec pin to a data pin",
            (await PostJson(
                "/api/flows",
                new
                {
                    name = "Bad",
                    graph = JsonSerializer.Serialize(execToData),
                })).AssertUnprocessableContent()
            .Json()
            .GetProperty("error")
            .GetString());
    }


    [Fact]
    public async Task ItListensToThePatternsOfItsTriggers()
    {
        await LoginAs();

        var flow = await CreateFlow(HotfixGraph());

        Assert.Equal(
            ["pr.*"],
            flow.GetProperty("listen")
                .EnumerateArray()
                .Select(pattern => pattern.GetString()));
    }


    [Fact]
    public async Task AMatchingEventRunsTheTrueBranch()
    {
        await LoginAs();
        var flow = await CreateFlow(HotfixGraph());

        await Trigger("pr.opened", new { title = "hotfix: login loop" });
        await ProcessQueue();

        var emitted = Assert.Single(await FlowEvents());
        var details = JsonDocument.Parse(emitted.Details).RootElement;
        Assert.Equal("deploy.requested", details.GetProperty("event").GetString());
        Assert.Equal(
            "hotfix: login loop",
            details.GetProperty("payload")
                .GetProperty("title")
                .GetString());
        Assert.Equal(
            "pr.opened",
            details.GetProperty("payload")
                .GetProperty("from")
                .GetString());
        Assert.Equal("Hotfixes", details.GetProperty("flow").GetString());

        var run = await LastRun(flow);
        Assert.Equal("succeeded", run.GetProperty("status").GetString());
        Assert.Equal(["start", "branch", "emit"], NodesOf(run));
    }


    [Fact]
    public async Task AnotherEventRunsTheFalseBranch()
    {
        await LoginAs();
        var flow = await CreateFlow(HotfixGraph());

        await Trigger("pr.opened", new { title = "feat: dark mode" });
        await ProcessQueue();

        Assert.Empty(await FlowEvents());
        var run = await LastRun(flow);
        Assert.Equal(["start", "branch", "log"], NodesOf(run));
        Assert.Equal(
            "notified \"skipped feat: dark mode\"",
            run.GetProperty("steps")[2]
                .GetProperty("message")
                .GetString());
    }


    [Fact]
    public async Task AMissingFieldReadsItsWiredDefaultValue()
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
                        type = "event.received",
                        inputs = new { pattern = "pr.*" },
                    },
                    new
                    {
                        id = "name",
                        type = "value.field",
                        inputs = new { path = "author.name" },
                    },
                    new
                    {
                        id = "login",
                        type = "value.field",
                        inputs = new { path = "author.login" },
                    },
                    new
                    {
                        id = "someone",
                        type = "value.text",
                        inputs = new { template = "someone" },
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
                    Edge("start", "then", "notify", "exec"), Edge("someone", "text", "login", "fallback"),
                    Edge("login", "value", "name", "fallback"), Edge("name", "value", "debug", "value"),
                    Edge("debug", "value", "notify", "message"),
                },
            });

        await Trigger("pr.opened", new { author = new { login = "ada" } });
        await Trigger("pr.opened", new { });
        await ProcessQueue();

        var runs = (await Get($"/api/flows/{flow.GetProperty("id").GetInt64()}/runs")).AssertOk().Json();
        Assert.Equal("ada", DebugMessageOf(runs[1]));
        Assert.Equal("someone", DebugMessageOf(runs[0]));
        Assert.Equal(["start", "debug", "notify"], NodesOf(runs[0]));
    }


    [Fact]
    public async Task AMissingFieldWithoutDefaultValueFailsTheRun()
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
                        type = "event.received",
                        inputs = new { pattern = "pr.*" },
                    },
                    new
                    {
                        id = "name",
                        type = "value.field",
                        inputs = new { path = "author.name" },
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
                    Edge("start", "then", "notify", "exec"), Edge("name", "value", "debug", "value"),
                    Edge("debug", "value", "notify", "message"),
                },
            });

        await Trigger("pr.opened", new { author = new { name = (string?)null } });
        await Trigger("pr.opened", new { });
        await ProcessQueue();

        var runs = (await Get($"/api/flows/{flow.GetProperty("id").GetInt64()}/runs")).AssertOk().Json();
        Assert.Equal("succeeded", runs[1].GetProperty("status").GetString());
        Assert.Equal("failed", runs[0].GetProperty("status").GetString());
        Assert.Contains(
            runs[0].GetProperty("steps").EnumerateArray(),
            step => step.GetProperty("error")
                .GetString()
                ?.Contains("author.name") == true);
    }


    [Fact]
    public async Task ADefaultValueIsOnlyWired()
    {
        await LoginAs();
        var graph = new
        {
            nodes = new object[]
            {
                new
                {
                    id = "name",
                    type = "value.field",
                    inputs = new
                    {
                        path = "author.name",
                        fallback = "someone",
                    },
                },
            },
            edges = Array.Empty<object>(),
        };

        var refused = (await PostJson(
                "/api/flows",
                new
                {
                    name = "Inline",
                    graph = JsonSerializer.Serialize(graph),
                })).AssertUnprocessableContent()
            .Json();

        Assert.Equal(
            "fallback of node name only takes its value from an edge, got an inline value",
            refused.GetProperty("error").GetString());
    }


    [Fact]
    public async Task ANodeKeepsItsCommentAndOnlyText()
    {
        await LoginAs();

        object Graph(object comment) =>
            new
            {
                nodes = new object[]
                {
                    new
                    {
                        id = "start",
                        type = "event.received",
                        inputs = new { pattern = "pr.*" },
                        comment,
                    },
                },
                edges = Array.Empty<object>(),
            };

        var flow = await CreateFlow(Graph("Pull requests of every repository"));

        var stored = JsonDocument.Parse(flow.GetProperty("graph").GetString()!).RootElement;
        Assert.Equal(
            "Pull requests of every repository",
            stored.GetProperty("nodes")[0]
                .GetProperty("comment")
                .GetString());
        (await PostJson(
            "/api/flows",
            new
            {
                name = "Commented",
                graph = JsonSerializer.Serialize(Graph(42)),
            })).AssertUnprocessableContent();
        (await PostJson(
            "/api/flows",
            new
            {
                name = "Commented",
                graph = JsonSerializer.Serialize(Graph(new string('c', FlowGraph.MaxCommentLength + 1))),
            })).AssertUnprocessableContent();
    }


    [Fact]
    public async Task APausedFlowDoesNotRun()
    {
        await LoginAs();
        var flow = await CreateFlow(HotfixGraph());
        (await PutJson(
            $"/api/flows/{flow.GetProperty("id").GetInt64()}",
            new
            {
                name = "Hotfixes",
                graph = JsonSerializer.Serialize(HotfixGraph()),
                enabled = false,
            })).AssertOk();

        await Trigger("pr.opened", new { title = "hotfix: login loop" });
        await ProcessQueue();

        Assert.Empty(await FlowEvents());
        Assert.Equal(
            0,
            (await Get($"/api/flows/{flow.GetProperty("id").GetInt64()}/runs")).AssertOk()
            .Json()
            .GetArrayLength());
    }


    [Fact]
    public async Task ATestRunSaysWhatItWouldDo()
    {
        await LoginAs();
        var flow = await CreateFlow(HotfixGraph());

        var run = (await PostJson(
                $"/api/flows/{flow.GetProperty("id").GetInt64()}/runs",
                new
                {
                    type = "pr.opened",
                    payload = new { title = "hotfix: x" },
                })).AssertCreated()
            .Json();

        Assert.True(run.GetProperty("manual").GetBoolean());
        Assert.Equal(
            """would emit deploy.requested {"title":"hotfix: x","from":"pr.opened"}""",
            run.GetProperty("steps")[2]
                .GetProperty("message")
                .GetString());
        Assert.Empty(await FlowEvents());
    }


    [Fact]
    public async Task ARunIsDeletedAlone()
    {
        await LoginAs();
        var flow = await CreateFlow(HotfixGraph());
        var other = await CreateFlow(HotfixGraph(), "Other");
        var runs = $"/api/flows/{flow.GetProperty("id").GetInt64()}/runs";
        var kept = (await PostJson(
                runs,
                new
                {
                    type = "pr.opened",
                    payload = new { title = "kept" },
                })).AssertCreated()
            .Json();
        var deleted = (await PostJson(
                runs,
                new
                {
                    type = "pr.opened",
                    payload = new { title = "deleted" },
                })).AssertCreated()
            .Json();

        (await Delete($"/api/flows/{other.GetProperty("id").GetInt64()}/runs/{deleted.GetProperty("id").GetInt64()}"))
            .AssertNotFound();
        (await Delete($"{runs}/{deleted.GetProperty("id").GetInt64()}")).AssertNoContent();
        (await Delete($"{runs}/{deleted.GetProperty("id").GetInt64()}")).AssertNotFound();

        Assert.Equal(
            [kept.GetProperty("id").GetInt64()],
            (await Get(runs)).AssertOk()
            .Json()
            .EnumerateArray()
            .Select(run => run.GetProperty("id").GetInt64()));
    }


    [Fact]
    public async Task ClearingTheRunsOfAFlowKeepsTheOthers()
    {
        await LoginAs();
        var flow = await CreateFlow(HotfixGraph());
        var other = await CreateFlow(HotfixGraph(), "Other");
        await Trigger("pr.opened", new { title = "hotfix: x" });
        await ProcessQueue();

        (await Delete($"/api/flows/{flow.GetProperty("id").GetInt64()}/runs")).AssertNoContent();

        Assert.Equal(
            0,
            (await Get($"/api/flows/{flow.GetProperty("id").GetInt64()}/runs")).AssertOk()
            .Json()
            .GetArrayLength());
        Assert.Equal(
            1,
            (await Get($"/api/flows/{other.GetProperty("id").GetInt64()}/runs")).AssertOk()
            .Json()
            .GetArrayLength());
        Assert.NotEmpty(await FlowEvents());
    }


    [Fact]
    public async Task AFlowCannotAnswerAnEventWithItsOwnType()
    {
        await LoginAs();
        var flow = await CreateFlow(HotfixGraph(emitted: "pr.opened"));

        await Trigger("pr.opened", new { title = "hotfix: x" });
        await ProcessQueue();

        Assert.Empty(await FlowEvents());
        var run = await LastRun(flow);
        Assert.Equal("failed", run.GetProperty("status").GetString());
        Assert.Equal(
            "a flow may not answer pr.opened with an event of the same type",
            run.GetProperty("steps")[2]
                .GetProperty("error")
                .GetString());
    }


    [Fact]
    public async Task FlowsAnsweringEachOtherStopAtTheChainLimit()
    {
        await LoginAs();
        // a.0 → a.1 → a.2 ...: each flow answers the previous type with the next one
        for (var index = 0; index < 8; index++)
        {
            await CreateFlow(
                new
                {
                    nodes = new object[]
                    {
                        new
                        {
                            id = "start",
                            type = "event.received",
                            inputs = new { pattern = $"chain.e{index}" },
                        },
                        new
                        {
                            id = "emit",
                            type = "action.emit",
                            inputs = new { type = $"chain.e{index + 1}" },
                        },
                    },
                    edges = new object[] { Edge("start", "then", "emit", "exec") },
                },
                $"Chain {index}");
        }

        await Trigger("chain.e0", new { });
        await ProcessQueue();

        Assert.Equal(5, (await FlowEvents()).Count);
    }
}
