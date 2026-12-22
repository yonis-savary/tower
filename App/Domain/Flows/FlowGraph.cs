using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace App.Domain.Flows;

// `Inputs` holds the inline values of the pins of the node, used while no edge reaches them
public sealed record FlowNode(
    string Id,
    string Type,
    IReadOnlyDictionary<string, JsonNode?> Inputs,
    bool Debug = false);

public sealed record FlowEdge(string Source, string SourcePin, string Target, string TargetPin);

// A value set when the flow is configured, read by the Variable block and the {var.name} templates: a run never changes it
public sealed record FlowVariable(string Name, FlowPinType Type, JsonNode? Value);

// The position and the comment of a node only matter to the editor: kept in the stored document, never read here
public sealed partial class FlowGraph(
    IReadOnlyList<FlowNode> nodes,
    IReadOnlyList<FlowEdge> edges,
    IReadOnlyList<FlowVariable>? variables = null)
{
    public const int MaxCommentLength = 2000;
    public const int MaxVariables = 50;

    // The data types a variable may hold, as a pin names them
    public static readonly IReadOnlyDictionary<string, FlowPinType> VariableTypes = new Dictionary<string, FlowPinType>
    {
        ["text"] = FlowPinType.Text,
        ["number"] = FlowPinType.Number,
        ["boolean"] = FlowPinType.Boolean,
        ["json"] = FlowPinType.Json,
    };

    public IReadOnlyList<FlowNode> Nodes { get; } = nodes;

    public IReadOnlyList<FlowEdge> Edges { get; } = edges;

    public IReadOnlyList<FlowVariable> Variables { get; } = variables ?? [];


    public FlowVariable? VariableOf(string name) => Variables.FirstOrDefault(variable => variable.Name == name);


    public FlowNode? NodeOf(string id) => Nodes.FirstOrDefault(node => node.Id == id);


    public IEnumerable<FlowEdge> EdgesFrom(string node, string pin) =>
        Edges.Where(edge => edge.Source == node && edge.SourcePin == pin);


    public FlowEdge? EdgeInto(string node, string pin) =>
        Edges.FirstOrDefault(edge => edge.Target == node && edge.TargetPin == pin);


    public static FlowGraph Parse(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new FormatException("the graph must be a JSON object");

        return new FlowGraph(
            [.. ListOf(root, "nodes").Select((node, index) => NodeOf(node, index))],
            [.. ListOf(root, "edges").Select((edge, index) => EdgeOf(edge, index))],
            VariablesOf(ListOf(root, "variables")));
    }


    static IReadOnlyList<FlowVariable> VariablesOf(JsonArray list)
    {
        if (list.Count > MaxVariables)
            throw new FormatException($"a flow holds {MaxVariables} variables at most, got {list.Count}");

        var variables = list.Select((variable, index) => VariableOf(variable, index)).ToList();
        if (variables.GroupBy(variable => variable.Name).FirstOrDefault(same => same.Count() > 1) is { } repeated)
            throw new FormatException(
                $"variable names must be unique, {repeated.Key} is used {repeated.Count()} times");

        return variables;
    }


    static FlowVariable VariableOf(JsonNode? variable, int index)
    {
        var path = $"variables.{index}";
        if (variable is not JsonObject values)
            throw new FormatException($"{path} must be an object");

        var name = values["name"] is JsonValue given && given.GetValueKind() == JsonValueKind.String
            ? given.GetValue<string>()
            : "";
        if (!VariableName().IsMatch(name))
            throw new FormatException(
                $"{path}.name must be a letter or _ followed by up to 63 letters, digits or _, got \"{name}\"");

        var typeName = values["type"] is JsonValue type && type.GetValueKind() == JsonValueKind.String
            ? type.GetValue<string>()
            : "";
        if (!VariableTypes.TryGetValue(typeName, out var kind))
            throw new FormatException(
                $"{path}.type must be one of {string.Join(", ", VariableTypes.Keys)}, got \"{typeName}\"");

        var value = values["value"]?.DeepClone();
        var valid = kind switch
        {
            FlowPinType.Text => value?.GetValueKind() == JsonValueKind.String,
            FlowPinType.Number => value?.GetValueKind() == JsonValueKind.Number,
            FlowPinType.Boolean => value?.GetValueKind() is JsonValueKind.True or JsonValueKind.False,
            _ => true,
        };
        if (!valid)
            throw new FormatException($"{path}.value of variable {name} must be a {typeName}");

        return new FlowVariable(name, kind, value);
    }


    // The name of a variable is written in {var.name}: no dot, so that it never reads as a path
    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,63}$")]
    private static partial Regex VariableName();


    static JsonArray ListOf(JsonObject root, string key) =>
        root[key] switch
        {
            null => [],
            JsonArray list => list,
            _ => throw new FormatException($"{key} must be a list"),
        };


    static FlowNode NodeOf(JsonNode? node, int index)
    {
        if (node is not JsonObject values)
            throw new FormatException($"nodes.{index} must be an object");

        var inputs = values["inputs"] switch
        {
            null => new Dictionary<string, JsonNode?>(),
            JsonObject given => given.ToDictionary(input => input.Key, input => input.Value?.DeepClone()),
            _ => throw new FormatException($"nodes.{index}.inputs must be an object"),
        };

        if (values["comment"] is { } comment && (comment.GetValueKind() != JsonValueKind.String
                                                 || comment.GetValue<string>().Length > MaxCommentLength))
            throw new FormatException(
                $"nodes.{index}.comment must be a string of {MaxCommentLength} characters at most");

        var debug = values["debug"] switch
        {
            null => false,
            JsonValue flag when flag.GetValueKind() is JsonValueKind.True or JsonValueKind.False =>
                flag.GetValue<bool>(),
            _ => throw new FormatException($"nodes.{index}.debug must be a boolean"),
        };

        return new FlowNode(
            TextOf(values, "id", $"nodes.{index}"),
            TextOf(values, "type", $"nodes.{index}"),
            inputs,
            debug);
    }


    static FlowEdge EdgeOf(JsonNode? edge, int index)
    {
        if (edge is not JsonObject values)
            throw new FormatException($"edges.{index} must be an object");

        var path = $"edges.{index}";
        return new FlowEdge(
            TextOf(values, "source", path),
            TextOf(values, "source_pin", path),
            TextOf(values, "target", path),
            TextOf(values, "target_pin", path));
    }


    static string TextOf(JsonObject values, string key, string path) =>
        values[key] is JsonValue value && value.GetValueKind() == JsonValueKind.String
                                       && value.GetValue<string>() is { Length: > 0 and <= 100 } text
            ? text
            : throw new FormatException($"{path}.{key} must be a string of 1 to 100 characters");
}
