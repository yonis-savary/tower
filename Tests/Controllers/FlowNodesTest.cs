using System.Text.Json;
using App.Configuration;
using App.Domain.Flows;
using App.Infrastructure.Sandbox;
using App.Models;
using App.Queues;
using Cube.Core;
using Cube.Env.Configuration;
using Cube.Testing;
using Cube.Web.Http;
using Cube.Web.Routing;
using Tests.Support;

namespace Tests.Controllers;

public sealed class FlowNodesTest : TowerTestCase
{
    static object Edge(string source, string sourcePin, string target, string targetPin) =>
        new
        {
            source,
            source_pin = sourcePin,
            target,
            target_pin = targetPin,
        };


    static object Node(string id, string type, object? inputs = null) =>
        new
        {
            id,
            type,
            position = new
            {
                x = 0,
                y = 0,
            },
            inputs = inputs ?? new { },
        };


    // Each probe is a notification whose message reads one output: a test run writes the value in its note
    static object Probes(params (string Id, object Node, string Output)[] probes) =>
        new
        {
            nodes = new[] { Node("start", "event.received", new { pattern = "test.*" }) }
                .Concat(
                    probes.SelectMany(probe =>
                        new[] { probe.Node, Node($"show_{probe.Id}", "action.notify", new { title = "t" }) }))
                .ToArray(),
            edges = probes.SelectMany(probe => new[]
                {
                    Edge("start", "then", $"show_{probe.Id}", "exec"),
                    Edge(probe.Id, probe.Output, $"show_{probe.Id}", "message"),
                })
                .ToArray(),
        };


    async Task<long> CreateFlow(object graph) =>
        (await PostJson(
            "/api/flows",
            new
            {
                name = "Nodes",
                graph = JsonSerializer.Serialize(graph),
            })).AssertCreated()
        .Json()
        .GetProperty("id")
        .GetInt64();


    async Task<JsonElement> TestRun(long flow, object? payload = null) =>
        (await PostJson(
            $"/api/flows/{flow}/runs",
            new
            {
                type = "test.run",
                payload = payload ?? new { },
            })).AssertCreated()
        .Json();


    static JsonElement StepOf(JsonElement run, string node) =>
        run.GetProperty("steps")
            .EnumerateArray()
            .First(step => step.GetProperty("node").GetString() == node);


    // The note of a test notification: would notify "t": <message> (<url>)
    static string ShownBy(JsonElement run, string probe)
    {
        var note = StepOf(run, $"show_{probe}")
            .GetProperty("message")
            .GetString()!;
        var start = note.IndexOf("\": ", StringComparison.Ordinal) + 3;
        return note[start..note.LastIndexOf(" (", StringComparison.Ordinal)];
    }


    static async Task ProcessQueue<TQueue>() where TQueue : Cube.Queues.JobQueue
    {
        var queue = Inject<TQueue>();
        while (await queue.ProcessNext())
        {
        }
    }


    [Fact]
    public async Task TheValueBlocksComputeTheirResult()
    {
        await LoginAs();
        var flow = await CreateFlow(
            Probes(
                ("object", Node(
                    "object",
                    "value.object",
                    new
                    {
                        key_1 = "title",
                        value_1 = "{payload.title}",
                        key_2 = "count",
                        value_2 = 3,
                    }), "object"),
                ("extract", Node(
                    "extract",
                    "value.string",
                    new
                    {
                        text = "{payload.branch}",
                        @operator = "extract",
                        argument = "([A-Z]+-\\d+)",
                    }), "result"),
                ("split", Node(
                    "split",
                    "value.string",
                    new
                    {
                        text = "a,b",
                        @operator = "split",
                    }), "result"),
                ("math", Node(
                    "math",
                    "value.math",
                    new
                    {
                        a = 7,
                        @operator = "divide",
                        b = 2,
                    }), "result"),
                ("date", Node(
                    "date",
                    "value.date",
                    new
                    {
                        date = "2026-12-07T08:00:00Z",
                        shift = 1,
                        unit = "days",
                        format = "yyyy-MM-dd HH:mm",
                    }), "date"),
                ("select", Node(
                    "select",
                    "value.select",
                    new
                    {
                        condition = true,
                        if_true = "yes",
                        if_false = "no",
                    }), "value")));

        var run = await TestRun(
            flow,
            new
            {
                title = "Dark mode",
                branch = "feature/SCRUM-123-dark",
            });

        Assert.Equal("succeeded", run.GetProperty("status").GetString());
        Assert.Equal("{\"title\":\"Dark mode\",\"count\":3}", ShownBy(run, "object"));
        Assert.Equal("SCRUM-123", ShownBy(run, "extract"));
        Assert.Equal("[\"a\",\"b\"]", ShownBy(run, "split"));
        Assert.Equal("3.5", ShownBy(run, "math"));
        Assert.Equal("2026-12-08 09:00", ShownBy(run, "date"));
        Assert.Equal("yes", ShownBy(run, "select"));
    }


    [Fact]
    public async Task ADivisionByZeroFailsTheRun()
    {
        await LoginAs();
        var flow = await CreateFlow(
            Probes(
                ("math", Node(
                    "math",
                    "value.math",
                    new
                    {
                        a = 1,
                        @operator = "divide",
                        b = 0,
                    }), "result")));

        var run = await TestRun(flow);

        Assert.Equal("failed", run.GetProperty("status").GetString());
        Assert.Contains(
            "divide by zero",
            StepOf(run, "show_math")
                .GetProperty("error")
                .GetString());
    }


    [Fact]
    public async Task EveryStepKeepsItsDuration()
    {
        await LoginAs();
        var flow = await CreateFlow(
            Probes(
                ("select", Node(
                    "select",
                    "value.select",
                    new
                    {
                        condition = false,
                        if_false = "no",
                    }), "value")));

        var run = await TestRun(flow);

        Assert.All(
            run.GetProperty("steps").EnumerateArray(),
            step => Assert.True(step.GetProperty("duration_ms").GetInt64() >= 0));
    }


    [Fact]
    public async Task TheCatalogHoldsABlockPerReadToolOfTower()
    {
        await LoginAs();

        var catalog = (await Get("/api/flows/catalog")).AssertOk()
            .Json()
            .EnumerateArray()
            .ToDictionary(kind => kind.GetProperty("type").GetString()!);

        var search = catalog["tower.search_workspace"];
        Assert.Equal("tower", search.GetProperty("category").GetString());
        Assert.False(string.IsNullOrEmpty(search.GetProperty("title").GetString()));
        Assert.Contains(
            search.GetProperty("inputs").EnumerateArray(),
            pin => pin.GetProperty("name").GetString() == "q");
        Assert.DoesNotContain("tower.create_task", catalog.Keys);
    }


    [Fact]
    public async Task ATowerBlockReadsTheWorkspaceWithTheRightsOfTheAuthor()
    {
        var user = await LoginAs();
        (await PostJson("/api/tasks", new { title = "Written by hand" })).AssertCreated();
        var flow = await CreateFlow(
            new
            {
                nodes = new[]
                {
                    Node("start", "event.received", new { pattern = "test.*" }),
                    Node("search", "tower.search_workspace", new { q = "{payload.q}" }),
                    Node("show_search", "action.notify", new { title = "t" }),
                },
                edges = new[]
                {
                    Edge("start", "then", "search", "exec"), Edge("search", "then", "show_search", "exec"),
                    Edge("search", "result", "show_search", "message"),
                },
            });

        var run = await TestRun(flow, new { q = "Written" });

        Assert.Equal("succeeded", run.GetProperty("status").GetString());
        Assert.Contains("Written by hand", ShownBy(run, "search"));
        Assert.Equal(
            0,
            await ApiToken.Select()
                .Where("flow", flow)
                .CountAsync());

        var workspace = WorkspaceOf(user);
        workspace.McpAccess = "blocked";
        await workspace.SaveAsync();
        Assert.Contains(
            "blocked",
            StepOf(await TestRun(flow, new { q = "Written" }), "search")
                .GetProperty("error")
                .GetString());
    }


    [Fact]
    public async Task ADailyScheduleIsDueAtItsTimeOnTheTickedDays()
    {
        await LoginAs();
        await CreateFlow(
            new
            {
                nodes = new[]
                {
                    Node("start", "schedule.daily", new { time = "09:00" }),
                    Node("action", "action.notify", new { title = "morning" }),
                },
                edges = new[] { Edge("start", "then", "action", "exec") },
            });
        var runner = Inject<FlowRunner>();

        // Europe/Paris is UTC+1 in December; 2026-12-07 is a Monday, 2026-12-12 a Saturday
        Assert.Single(await runner.DueSchedules(new DateTime(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc)));
        Assert.Empty(await runner.DueSchedules(new DateTime(2026, 12, 7, 8, 1, 0, DateTimeKind.Utc)));
        Assert.Empty(await runner.DueSchedules(new DateTime(2026, 12, 12, 8, 0, 0, DateTimeKind.Utc)));

        (await PostJson(
            "/api/flows",
            new
            {
                name = "Broken",
                graph = JsonSerializer.Serialize(
                    new
                    {
                        nodes = new[] { Node("start", "schedule.daily", new { time = "25:00" }) },
                        edges = Array.Empty<object>(),
                    }),
            })).AssertUnprocessableContent();
    }


    [Fact]
    public async Task AnAsyncScriptLetsTheRunGoOnAndRunsAfterIt()
    {
        var calls = 0;
        MockHttp<SandboxFetcher>(
            Route.Post(
                "/runs",
                (Request request) =>
                {
                    calls++;
                    return Response.Json(
                        new
                        {
                            status = "succeeded",
                            exit_code = 0,
                            stdout = "",
                            stderr = "",
                            truncated = false,
                            duration_ms = 12,
                            next = new[]
                            {
                                new
                                {
                                    type = "script.done",
                                    payload = new { },
                                },
                            },
                        });
                }));
        Scope.Current.Provide(
            Configuration.FromSource(new TowerConfiguration()).Add(new SandboxConfiguration("sandbox-test-token")));
        await LoginAs();
        var flow = await CreateFlow(
            new
            {
                nodes = new[]
                {
                    Node("start", "event.received", new { pattern = "pr.opened" }), Node(
                        "script",
                        "action.script",
                        new
                        {
                            source = "print('hi')",
                            @async = true,
                        }),
                },
                edges = new[] { Edge("start", "then", "script", "exec") },
            });

        (await PostJson(
            "/api/events",
            new
            {
                type = "pr.opened",
                payload = "{}",
            })).AssertNoContent();
        await ProcessQueue<FlowQueue>();

        var run = (await Get($"/api/flows/{flow}/runs")).AssertOk().Json()[0];
        Assert.Equal("succeeded", run.GetProperty("status").GetString());
        Assert.Equal(
            "started in the background",
            StepOf(run, "script")
                .GetProperty("message")
                .GetString());
        Assert.Equal(0, calls);

        await ProcessQueue<ScriptQueue>();

        Assert.Equal(1, calls);
        Assert.Equal(
            1,
            await History.Select()
                .Where("origin", "flow")
                .CountAsync());
    }
}
