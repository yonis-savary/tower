using System.Text.Json;
using System.Text.Json.Nodes;
using App.Infrastructure.Mcp;
using Cube.Web.Http;

namespace App.Domain.Flows.Nodes;

// Calls one MCP tool with a token of the run: each argument of the tool is a pin, left out of the call while empty.
// `then` gives what the tool answered, `failed` why it refused
public sealed class TowerTool(McpToolRoute tool) : FlowAction
{
    public const string Prefix = "tower.";
    public const string Failed = "failed";

    // The token outlives the call by this margin, as long as a route may take
    const int TokenSeconds = 60;

    readonly IReadOnlyDictionary<string, string> argumentTypes = ArgumentTypesOf(tool);

    public override string Type => Prefix + tool.Name;

    public override FlowNodeCategory Category => FlowNodeCategory.Tower;

    public override string? Title => tool.Title;

    public override string? Description => tool.Description;

    protected override IReadOnlyList<FlowPin> DataInputs =>
        [.. argumentTypes.Select(argument => PinOf(argument.Key, argument.Value))];

    protected override IReadOnlyList<FlowPin> DataOutputs => [FlowPin.Json("result"), FlowPin.Text("error")];

    protected override IReadOnlyList<string> ExecOutputs => [Then, Failed];


    public override async Task<string?> Execute(FlowStep step)
    {
        var arguments = new Dictionary<string, JsonElement>();
        foreach (var (name, type) in argumentTypes)
        {
            if (ArgumentOf(name, type, await step.Value(name)) is { } argument)
                arguments[name] = argument;
        }

        var run = step.Run;
        var (token, _) = await run.Tokens.CreateForFlow(run.Flow, DateTime.UtcNow.AddSeconds(TokenSeconds));
        try
        {
            if (await run.Tokens.IsBlocked(token))
                throw new FlowNodeFailure(
                    "AI agent access (MCP) is blocked in this workspace: its settings must open it for reading");

            var (result, refusal) = await Inject<McpServer>()
                .CallTool(token, tool.Name, arguments, new Request("POST", "/mcp", scheme: "https"));
            var text = result?["content"]?[0]?["text"]?.GetValue<string>();
            if (result is null || result["isError"]?.GetValue<bool>() == true)
            {
                step.Output("error", JsonValue.Create(refusal ?? text));
                step.Note($"{tool.Name} refused: {refusal ?? text}");
                return Failed;
            }

            step.Output("result", ValueOf(text));
            step.Note($"{tool.Name} answered");
            return Then;
        }
        finally
        {
            await run.Tokens.Revoke(token);
        }
    }


    static JsonElement? ArgumentOf(string name, string type, JsonNode? value)
    {
        if (value is null || value is JsonValue scalar && scalar.GetValueKind() == JsonValueKind.String
                                                       && scalar.GetValue<string>() == "")
            return null;

        return type switch
        {
            "integer" => JsonSerializer.SerializeToElement(
                FlowValues.Number(value) is { } number && number % 1 == 0
                    ? (long)number
                    : throw NotA(name, "whole number", value)),
            "number" => JsonSerializer.SerializeToElement(
                FlowValues.Number(value) ?? throw NotA(name, "number", value)),
            "boolean" => JsonSerializer.SerializeToElement(FlowValues.Boolean(value)),
            "string" => JsonSerializer.SerializeToElement(FlowValues.Text(value)),
            _ => FlowValues.Element(value),
        };
    }


    static FlowNodeFailure NotA(string name, string expected, JsonNode value) =>
        new($"{name} must be a {expected}, got {FlowValues.Text(value)}");


    // Scalars are written as text, so that an empty field leaves the argument out; a boolean starts unset
    static FlowPin PinOf(string name, string type) =>
        type switch
        {
            "integer" or "number" or "string" => FlowPin.Text(name, null),
            "boolean" => new FlowPin(name, FlowPinType.Boolean),
            _ => FlowPin.Json(name),
        };


    static JsonNode? ValueOf(string? text)
    {
        if (text is null)
            return null;

        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return JsonValue.Create(text);
        }
    }


    // A nullable argument is described as ["integer", "null"]: its type is the other one
    static Dictionary<string, string> ArgumentTypesOf(McpToolRoute tool) =>
        (tool.InputSchema["properties"] as JsonObject ?? []).ToDictionary(
            property => property.Key,
            property => property.Value?["type"] switch
            {
                JsonValue single => single.GetValue<string>(),
                JsonArray several => several.Select(type => type?.GetValue<string>())
                    .FirstOrDefault(type => type is not "null") ?? "json",
                _ => "json",
            });
}
