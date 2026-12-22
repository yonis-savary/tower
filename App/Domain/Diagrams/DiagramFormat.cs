using System.Text.Json;
using System.Text.Json.Nodes;

namespace App.Domain.Diagrams;

public sealed record DiagramNodeType(
    string Type,
    string Section,
    bool LabelRequired,
    IReadOnlyList<DiagramField> Fields);

public sealed record DiagramEdgeType(string Type, IReadOnlyList<DiagramField> Fields);

public static class DiagramFormat
{
    public const int MaxNodes = 300;
    public const int MaxEdges = 600;
    public const int MaxLabelLength = 200;
    public const int MaxDescriptionLength = 2000;
    public const int MaxMembers = 100;

    public static readonly IReadOnlyList<string> Visibilities = ["public", "protected", "private", "package"];

    static readonly DiagramShape Attribute = new(
        new DiagramText("name", MaxLabelLength, Required: true),
        new DiagramText("type", MaxLabelLength),
        new DiagramChoice("visibility", Visibilities),
        new DiagramFlag("static"));

    static readonly DiagramShape Method = new(
        new DiagramText("name", MaxLabelLength, Required: true),
        new DiagramText("parameters", 1000),
        new DiagramText("returns", MaxLabelLength),
        new DiagramChoice("visibility", Visibilities),
        new DiagramFlag("static"),
        new DiagramFlag("abstract"));

    static readonly DiagramField Attributes = new DiagramList("attributes", MaxMembers, Attribute);
    static readonly DiagramField Methods = new DiagramList("methods", MaxMembers, Method);

    public static readonly IReadOnlyList<DiagramNodeType> NodeTypes =
    [
        new("step", "flowchart", true, []),
        new("decision", "flowchart", true, []),
        new(
            "result",
            "flowchart",
            false,
            [
                new DiagramText("expected", MaxDescriptionLength), new DiagramText("actual", MaxDescriptionLength),
                new DiagramFlag("challenge")
            ]),
        new("state", "states", true, []),
        new("initial", "states", false, []),
        new("final", "states", false, []),
        new("class", "classes", true, [new DiagramFlag("abstract"), Attributes, Methods]),
        new("interface", "classes", true, [Attributes, Methods]),
        new(
            "enum",
            "classes",
            true,
            [new DiagramList("values", MaxMembers, new DiagramText("", MaxLabelLength, Required: true))]),
    ];

    static readonly DiagramField[] Cardinalities =
        [new DiagramText("from_cardinality", 20), new DiagramText("to_cardinality", 20)];

    public static readonly IReadOnlyList<DiagramEdgeType> EdgeTypes =
    [
        new("arrow", []),
        new("association", Cardinalities),
        new("composition", Cardinalities),
        new("aggregation", Cardinalities),
        new("inheritance", []),
        new("realization", []),
        new("dependency", []),
    ];

    public static readonly DiagramShape Node = new(
        new DiagramText("id", 100, Required: true),
        new DiagramChoice("type", [.. NodeTypes.Select(type => type.Type)], Required: true),
        new DiagramText("label", MaxLabelLength),
        new DiagramText("description", MaxDescriptionLength));

    public static readonly DiagramShape Edge = new(
        new DiagramText("from", 100, Required: true),
        new DiagramText("to", 100, Required: true),
        new DiagramChoice("type", [.. EdgeTypes.Select(type => type.Type)]),
        new DiagramText("label", MaxLabelLength));

    public static readonly DiagramShape Position = new(
        new DiagramNumber("x", Required: true),
        new DiagramNumber("y", Required: true));


    public static Dictionary<string, object?> Describe() =>
        new()
        {
            ["node"] = Node.Describe()["fields"],
            ["node_types"] = NodeTypes.Select(type => new Dictionary<string, object?>
                {
                    ["type"] = type.Type,
                    ["section"] = type.Section,
                    ["label_required"] = type.LabelRequired,
                    ["fields"] = type.Fields.Select(field => field.Describe()).ToList(),
                })
                .ToList(),
            ["edge"] = Edge.Describe()["fields"],
            ["edge_types"] = EdgeTypes.Select(type => new Dictionary<string, object?>
                {
                    ["type"] = type.Type,
                    ["fields"] = type.Fields.Select(field => field.Describe()).ToList(),
                })
                .ToList(),
        };


    public static DiagramNodeType? NodeTypeOf(string type) => NodeTypes.FirstOrDefault(known => known.Type == type);


    public static DiagramEdgeType? EdgeTypeOf(string type) => EdgeTypes.FirstOrDefault(known => known.Type == type);
}
