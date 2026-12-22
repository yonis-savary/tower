using System.Text.Json;
using System.Text.Json.Nodes;

namespace App.Domain.Diagrams;

public sealed record DiagramCheckResult(string? Content, string? Problem);

public static class DiagramCheck
{
    public const string DefaultEdgeType = "arrow";

    static readonly string[] DocumentKeys = ["nodes", "edges", "layout"];


    // The document to store: an edge without type is an arrow, and the position of a node the diagram no longer holds is
    // dropped, since an agent rewriting the nodes cannot be expected to clean the layout it never reads
    public static DiagramCheckResult Check(string json)
    {
        JsonObject document;
        try
        {
            document = JsonNode.Parse(json) as JsonObject
                       ?? throw new FormatException("the content must be a JSON object");
        }
        catch (Exception exception) when (exception is JsonException or FormatException)
        {
            return Refused($"content is not a valid diagram: {exception.Message}");
        }

        if (document.Select(entry => entry.Key).FirstOrDefault(key => !DocumentKeys.Contains(key)) is { } unknown)
            return Refused($"{unknown} is not a known field, expected one of {string.Join(", ", DocumentKeys)}");
        if (ListOf(document, "nodes", DiagramFormat.MaxNodes, out var nodes) is { } nodesProblem)
            return Refused(nodesProblem);
        if (ListOf(document, "edges", DiagramFormat.MaxEdges, out var edges) is { } edgesProblem)
            return Refused(edgesProblem);

        var problem = nodes.Select((node, index) => NodeProblem(node, $"nodes.{index}"))
                          .FirstOrDefault(found => found is not null)
                      ?? RepeatedIdProblem(nodes);
        if (problem is not null)
            return Refused(problem);

        var ids = nodes.Select(node => node!["id"]!.GetValue<string>()).ToHashSet();
        if (edges.Select((edge, index) => EdgeProblem(edge, $"edges.{index}", ids))
                .FirstOrDefault(found => found is not null) is { } edgeProblem)
            return Refused(edgeProblem);
        if (LayoutOf(document, ids, out var layout) is { } layoutProblem)
            return Refused(layoutProblem);

        foreach (var edge in edges.OfType<JsonObject>().Where(edge => edge["type"] is null))
            edge["type"] = DefaultEdgeType;

        return new DiagramCheckResult(
            new JsonObject
            {
                ["nodes"] = nodes.DeepClone(),
                ["edges"] = edges.DeepClone(),
                ["layout"] = layout,
            }.ToJsonString(),
            null);
    }


    static DiagramCheckResult Refused(string problem) => new(null, problem);


    static string? ListOf(JsonObject document, string key, int max, out JsonArray list)
    {
        list = [];
        switch (document[key])
        {
            case null:
                return null;
            case JsonArray given when given.Count > max:
                return $"a diagram holds {max} {key} at most, got {given.Count}";
            case JsonArray given:
                list = given;
                return null;
            default:
                return $"{key} must be a list";
        }
    }


    // The type is read first: it decides which fields the node may hold
    static string? NodeProblem(JsonNode? node, string path)
    {
        if (node is not JsonObject values)
            return $"{path} must be an object";

        var typeField = DiagramFormat.Node.Fields.First(field => field.Name == "type");
        if (values["type"] is not { } typeValue)
            return $"{path}.type is required";
        if (typeField.ProblemOf(typeValue, $"{path}.type") is { } typeProblem)
            return typeProblem;

        var type = DiagramFormat.NodeTypeOf(typeValue.GetValue<string>())!;
        var label = $"{path} ({type.Type}{IdOf(values)})";
        if (DiagramFormat.Node.With([.. type.Fields]).ProblemOf(values, path) is { } problem)
            return $"{label}: {problem[(path.Length + 1)..]}";
        if (type.LabelRequired && values["label"]?.GetValue<string>() is not { Length: > 0 })
            return $"{label}: label is required for a {type.Type}";

        return null;
    }


    static string IdOf(JsonObject values) =>
        values["id"] is JsonValue id && id.GetValueKind() == JsonValueKind.String
            ? $" {id.GetValue<string>()}"
            : "";


    static string? RepeatedIdProblem(JsonArray nodes) =>
        nodes.GroupBy(node => node!["id"]!.GetValue<string>()).FirstOrDefault(same => same.Count() > 1) is { } repeated
            ? $"node ids must be unique, {repeated.Key} is used {repeated.Count()} times"
            : null;


    static string? EdgeProblem(JsonNode? edge, string path, HashSet<string> ids)
    {
        if (edge is not JsonObject values)
            return $"{path} must be an object";

        var typeName = values["type"] is JsonValue typeValue && typeValue.GetValueKind() == JsonValueKind.String
            ? typeValue.GetValue<string>()
            : DefaultEdgeType;
        var shape = DiagramFormat.EdgeTypeOf(typeName) is { } type
            ? DiagramFormat.Edge.With([.. type.Fields])
            : DiagramFormat.Edge;
        if (shape.ProblemOf(values, path) is { } problem)
            return problem;

        var from = values["from"]!.GetValue<string>();
        var to = values["to"]!.GetValue<string>();
        if (!ids.Contains(from) || !ids.Contains(to))
            return $"{path} ({from} → {to}) joins {(ids.Contains(from) ? to : from)}, a node the diagram does not hold";

        return null;
    }


    static string? LayoutOf(JsonObject document, HashSet<string> ids, out JsonObject layout)
    {
        layout = [];
        if (document["layout"] is null)
            return null;
        if (document["layout"] is not JsonObject given)
            return "layout must be an object of positions by node id";

        foreach (var (id, position) in given)
        {
            if (position is null)
                return $"layout.{id} must be an object of x and y";
            if (DiagramFormat.Position.ProblemOf(position, $"layout.{id}") is { } problem)
                return problem;
            if (ids.Contains(id))
                layout[id] = position.DeepClone();
        }

        return null;
    }
}
