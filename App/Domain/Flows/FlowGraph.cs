using System.Text.Json;
using System.Text.Json.Nodes;

namespace App.Domain.Flows;

// `Inputs` holds the inline values of the pins of the node, used while no edge reaches them
public sealed record FlowNode(string Id, string Type, IReadOnlyDictionary<string, JsonNode?> Inputs, bool Debug = false);

public sealed record FlowEdge(string Source, string SourcePin, string Target, string TargetPin);

// The position and the comment of a node only matter to the editor: kept in the stored document, never read here
public sealed class FlowGraph(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowEdge> edges)
{
    public const int MaxCommentLength = 2000;

    public IReadOnlyList<FlowNode> Nodes { get; } = nodes;

    public IReadOnlyList<FlowEdge> Edges { get; } = edges;

    public FlowNode? NodeOf(string id) => Nodes.FirstOrDefault(node => node.Id == id);

    public IEnumerable<FlowEdge> EdgesFrom(string node, string pin) => Edges.Where(edge => edge.Source == node && edge.SourcePin == pin);

    public FlowEdge? EdgeInto(string node, string pin) => Edges.FirstOrDefault(edge => edge.Target == node && edge.TargetPin == pin);

    public static FlowGraph Parse(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new FormatException("the graph must be a JSON object");

        return new FlowGraph(
            [.. ListOf(root, "nodes").Select((node, index) => NodeOf(node, index))],
            [.. ListOf(root, "edges").Select((edge, index) => EdgeOf(edge, index))]);
    }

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

        if (values["comment"] is { } comment && (comment.GetValueKind() != JsonValueKind.String || comment.GetValue<string>().Length > MaxCommentLength))
            throw new FormatException($"nodes.{index}.comment must be a string of {MaxCommentLength} characters at most");

        var debug = values["debug"] switch
        {
            null => false,
            JsonValue flag when flag.GetValueKind() is JsonValueKind.True or JsonValueKind.False => flag.GetValue<bool>(),
            _ => throw new FormatException($"nodes.{index}.debug must be a boolean"),
        };

        return new FlowNode(TextOf(values, "id", $"nodes.{index}"), TextOf(values, "type", $"nodes.{index}"), inputs, debug);
    }

    static FlowEdge EdgeOf(JsonNode? edge, int index)
    {
        if (edge is not JsonObject values)
            throw new FormatException($"edges.{index} must be an object");

        var path = $"edges.{index}";
        return new FlowEdge(TextOf(values, "source", path), TextOf(values, "source_pin", path), TextOf(values, "target", path), TextOf(values, "target_pin", path));
    }

    static string TextOf(JsonObject values, string key, string path) =>
        values[key] is JsonValue value && value.GetValueKind() == JsonValueKind.String && value.GetValue<string>() is { Length: > 0 and <= 100 } text
            ? text
            : throw new FormatException($"{path}.{key} must be a string of 1 to 100 characters");
}
