using System.Text.Json;
using Tests.Support;

namespace Tests.Controllers;

public sealed class FlowDebugTest : TowerTestCase
{
    static object Edge(string source, string sourcePin, string target, string targetPin) =>
        new
        {
            source,
            source_pin = sourcePin,
            target,
            target_pin = targetPin,
        };


    static object Node(string id, string type, object inputs, bool debug = false) =>
        new
        {
            id,
            type,
            position = new
            {
                x = 0,
                y = 0,
            },
            inputs,
            debug,
        };


    // A notification shows the result of one function node
    static object Shown(object function, string output, bool debugNotify = false) =>
        new
        {
            nodes = new[]
            {
                Node("start", "event.received", new { pattern = "test.*" }), function,
                Node("show", "action.notify", new { title = "t" }, debugNotify),
            },
            edges = new[] { Edge("start", "then", "show", "exec"), Edge("f", output, "show", "message") },
        };


    async Task<JsonElement> RunOnce(object graph, object payload)
    {
        var flow = (await PostJson(
                "/api/flows",
                new
                {
                    name = "Debug",
                    graph = JsonSerializer.Serialize(graph),
                })).AssertCreated()
            .Json()
            .GetProperty("id")
            .GetInt64();
        return (await PostJson(
                $"/api/flows/{flow}/runs",
                new
                {
                    type = "test.run",
                    payload,
                })).AssertCreated()
            .Json();
    }


    static IEnumerable<JsonElement> StepsOf(JsonElement run, string node) =>
        run.GetProperty("steps")
            .EnumerateArray()
            .Where(step => step.GetProperty("node").GetString() == node);


    static string? DebugOf(JsonElement run, string node) =>
        StepsOf(run, node)
            .Single()
            .GetProperty("debug")
            .GetString();


    [Fact]
    public async Task ACompareInDebugWritesTheComparisonItMade()
    {
        await LoginAs();
        var compare = Node(
            "f",
            "value.compare",
            new
            {
                a = "{payload.branch}",
                @operator = "equals",
                b = "{payload.target:main}",
            },
            debug: true);

        var run = await RunOnce(Shown(compare, "result"), new { branch = "hotfix" });

        Assert.Equal("\"hotfix\" == \"main\" → false", DebugOf(run, "f"));
    }


    [Fact]
    public async Task ANodeOutOfDebugWritesNoLine()
    {
        await LoginAs();
        var compare = Node(
            "f",
            "value.compare",
            new
            {
                a = "x",
                @operator = "equals",
                b = "x",
            });

        var run = await RunOnce(Shown(compare, "result"), new { });

        Assert.Empty(StepsOf(run, "f"));
        Assert.Equal(
            JsonValueKind.Null,
            StepsOf(run, "show")
                .Single()
                .GetProperty("debug")
                .ValueKind);
    }


    [Fact]
    public async Task ANodeWithoutADescriptionOfItsOwnListsWhatItReadAndGave()
    {
        await LoginAs();
        var math = Node(
            "f",
            "value.math",
            new
            {
                a = 2,
                @operator = "add",
                b = 3,
            },
            debug: true);

        var run = await RunOnce(Shown(math, "result", debugNotify: true), new { });

        Assert.Equal("2 + 3 → 5", DebugOf(run, "f"));
        Assert.Equal("title=\"t\", message=5, url=\"\"", DebugOf(run, "show"));
    }


    [Fact]
    public async Task ADebugFlagThatIsNotABooleanIsRefused()
    {
        await LoginAs();
        var graph = new
        {
            nodes = new[]
            {
                new
                {
                    id = "start",
                    type = "event.received",
                    inputs = new { pattern = "*" },
                    debug = "yes",
                },
            },
            edges = Array.Empty<object>(),
        };

        var refusal = (await PostJson(
                "/api/flows",
                new
                {
                    name = "Bad",
                    graph = JsonSerializer.Serialize(graph),
                })).AssertUnprocessableContent()
            .Json();

        Assert.Contains("nodes.0.debug must be a boolean", refusal.GetProperty("error").GetString());
    }
}
