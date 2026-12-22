using System.Text.Json;
using Cube.Testing;
using Tests.Support;

namespace Tests.Controllers;

public sealed class FlowVariableTest : TowerTestCase
{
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


    static object Edge(string source, string sourcePin, string target, string targetPin) =>
        new
        {
            source,
            source_pin = sourcePin,
            target,
            target_pin = targetPin,
        };


    static readonly object[] Variables =
    [
        new
        {
            name = "tracking",
            type = "text",
            value = "DOFR901",
        },
        new
        {
            name = "threshold",
            type = "number",
            value = 15,
        },
        new
        {
            name = "loud",
            type = "boolean",
            value = true,
        },
        new
        {
            name = "filters",
            type = "json",
            value = new { status = "open" },
        },
    ];


    // A notification shows the variable block in its message, a template in its title
    static object
        Graph(
            object[] variables,
            string variable = "filters",
            string title = "Parcel {var.tracking} over {var.threshold}") =>
        new
        {
            nodes = new[]
            {
                Node("start", "event.received", new { pattern = "test.*" }),
                Node("read", "value.variable", new { variable }), Node("show", "action.notify", new { title }),
            },
            edges = new[] { Edge("start", "then", "show", "exec"), Edge("read", "value", "show", "message") },
            variables,
        };


    Task<ResponseAssert> Save(object graph) =>
        PostJson(
            "/api/flows",
            new
            {
                name = "Parcel",
                graph = JsonSerializer.Serialize(graph),
            });


    static string RefusalOf(ResponseAssert response) =>
        response.AssertUnprocessableContent()
            .Json()
            .GetProperty("error")
            .GetString()!;


    static JsonElement GraphOf(JsonElement flow) =>
        JsonDocument.Parse(flow.GetProperty("graph").GetString()!).RootElement;


    [Fact]
    public async Task TheVariableBlockAndTheTemplatesReadTheVariablesOfTheFlow()
    {
        await LoginAs();
        var flow = (await Save(Graph(Variables))).AssertCreated()
            .Json()
            .GetProperty("id")
            .GetInt64();

        var run = (await PostJson(
                $"/api/flows/{flow}/runs",
                new
                {
                    type = "test.run",
                    payload = new { },
                })).AssertCreated()
            .Json();

        Assert.Equal("succeeded", run.GetProperty("status").GetString());
        var note = run.GetProperty("steps")
            .EnumerateArray()
            .First(step => step.GetProperty("node").GetString() == "show")
            .GetProperty("message")
            .GetString();
        Assert.Contains("\"Parcel DOFR901 over 15\": {\"status\":\"open\"}", note);
    }


    [Fact]
    public async Task AVariableTheFlowDoesNotDefineIsRefused()
    {
        await LoginAs();

        Assert.Equal(
            "variable of node read names the variable missing, which the flow does not define",
            RefusalOf(await Save(Graph(Variables, variable: "missing"))));
        Assert.Equal(
            "title of node show uses {var.missing}, a variable the flow does not define",
            RefusalOf(await Save(Graph(Variables, title: "{var.missing}"))));
        Assert.Equal(
            "variable of node read must name a variable of the flow",
            RefusalOf(await Save(Graph(Variables, variable: ""))));
    }


    [Fact]
    public async Task AVariableIsNamedTypedAndGivenAValueOfItsType()
    {
        await LoginAs();

        Assert.Contains(
            "variables.0.name",
            RefusalOf(
                await Save(
                    Graph(
                    [
                        new
                        {
                            name = "with.dot",
                            type = "text",
                            value = "",
                        }
                    ]))));
        Assert.Contains(
            "variables.0.type",
            RefusalOf(
                await Save(
                    Graph(
                    [
                        new
                        {
                            name = "filters",
                            type = "date",
                            value = "",
                        }
                    ]))));
        Assert.Contains(
            "must be a number",
            RefusalOf(
                await Save(
                    Graph(
                    [
                        .. Variables, new
                        {
                            name = "count",
                            type = "number",
                            value = "3",
                        }
                    ]))));
        Assert.Contains(
            "is used 2 times",
            RefusalOf(
                await Save(
                    Graph(
                    [
                        .. Variables, new
                        {
                            name = "loud",
                            type = "boolean",
                            value = false,
                        }
                    ]))));
    }


    [Fact]
    public async Task ACopyAndAnImportKeepTheVariables()
    {
        await LoginAs();
        var source = (await Save(Graph(Variables))).AssertCreated()
            .Json()
            .GetProperty("id")
            .GetInt64();

        var copy = (await PostJson($"/api/flows/{source}/duplicate", new { })).AssertCreated().Json();
        var code = (await Get($"/api/flows/{source}/export")).AssertOk()
            .Json()
            .GetProperty("code")
            .GetString();
        await LoginAs("bob@tower.test");
        var imported = (await PostJson("/api/flows/import", new { code })).AssertCreated().Json();

        foreach (var flow in new[] { copy, imported })
        {
            var variables = GraphOf(flow).GetProperty("variables");
            Assert.Equal(4, variables.GetArrayLength());
            Assert.Equal("DOFR901", variables[0].GetProperty("value").GetString());
        }
    }
}
