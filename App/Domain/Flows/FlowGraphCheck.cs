using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace App.Domain.Flows;

// Once a graph passes, a run trusts every node, pin and edge it reads
public static partial class FlowGraphCheck
{
    public const int MaxNodes = 200;
    public const int MaxEdges = 500;


    public static string? ProblemOf(string json)
    {
        FlowGraph graph;
        try
        {
            graph = FlowGraph.Parse(json);
        }
        catch (Exception exception) when (exception is JsonException or FormatException)
        {
            return $"graph is not a valid flow: {exception.Message}";
        }

        if (graph.Nodes.Count > MaxNodes)
            return $"a flow holds {MaxNodes} nodes at most, got {graph.Nodes.Count}";
        if (graph.Edges.Count > MaxEdges)
            return $"a flow holds {MaxEdges} edges at most, got {graph.Edges.Count}";
        if (graph.Nodes.GroupBy(node => node.Id).FirstOrDefault(same => same.Count() > 1) is { } repeated)
            return $"node ids must be unique, {repeated.Key} is used {repeated.Count()} times";

        return graph.Nodes.Select(NodeProblem).FirstOrDefault(problem => problem is not null)
               ?? graph.Edges.Select(edge => EdgeProblem(graph, edge)).FirstOrDefault(problem => problem is not null)
               ?? DuplicateInputProblem(graph)
               ?? VariableProblem(graph);
    }


    // A variable a node names, as a setting or in a {var.name} template of an inline value, must be defined: a run
    // would otherwise fail, or render the template as written
    static string? VariableProblem(FlowGraph graph)
    {
        foreach (var node in graph.Nodes)
        {
            var type = FlowNodeType.Find(node.Type)!;
            foreach (var pin in type.Inputs.Where(pin => pin.Type == FlowPinType.Variable))
            {
                var name = FlowValues.Text(node.Inputs.GetValueOrDefault(pin.Name));
                if (name != "" && graph.VariableOf(name) is null)
                    return $"{pin.Name} of node {node.Id} names the variable {name}, which the flow does not define";
            }

            foreach (var (name, value) in node.Inputs)
            {
                if (type.InputOf(name) is not { Connectable: true }
                    || graph.Edges.Any(edge => edge.Target == node.Id && edge.TargetPin == name))
                    continue;

                if (TemplatedVariables(value).FirstOrDefault(used => graph.VariableOf(used) is null) is { } unknown)
                    return $"{name} of node {node.Id} uses {{var.{unknown}}}, a variable the flow does not define";
            }
        }

        return null;
    }


    static IEnumerable<string> TemplatedVariables(JsonNode? value) =>
        value switch
        {
            JsonValue scalar when scalar.GetValueKind() == JsonValueKind.String =>
                VariablePlaceholder()
                    .Matches(scalar.GetValue<string>())
                    .Select(match => match.Groups["name"].Value),
            JsonObject entries => entries.SelectMany(entry => TemplatedVariables(entry.Value)),
            JsonArray list => list.SelectMany(TemplatedVariables),
            _ => [],
        };


    // As EventPlaceholders reads a placeholder: the name stops at a brace or a colon
    [GeneratedRegex(@"\{var\.(?<name>[A-Za-z0-9_.]+)(?::[^{}]*)?\}")]
    private static partial Regex VariablePlaceholder();


    public static IReadOnlyList<string> PatternsOf(FlowGraph graph) =>
    [
        .. graph.Nodes
            .SelectMany(node => FlowNodeType.Find(node.Type) is FlowTrigger trigger ? trigger.PatternsOf(node) : [])
            .Distinct()
    ];


    static string? NodeProblem(FlowNode node)
    {
        if (FlowNodeType.Find(node.Type) is not { } type)
            return $"node {node.Id} has an unknown type, got {node.Type}";

        foreach (var (name, value) in node.Inputs)
        {
            if (type.InputOf(name) is not { IsExec: false } pin)
                return $"node {node.Id} ({node.Type}) has no data input {name}";
            if (!pin.Inline)
                return $"{name} of node {node.Id} only takes its value from an edge, got an inline value";
            if (pin.Options is { } options && !options.Contains(FlowValues.Text(value)))
                return
                    $"{name} of node {node.Id} must be one of {string.Join(", ", options)}, got {FlowValues.Text(value)}";
        }

        return type.ProblemOf(node);
    }


    static string? EdgeProblem(FlowGraph graph, FlowEdge edge)
    {
        var label = $"edge {edge.Source}.{edge.SourcePin} → {edge.Target}.{edge.TargetPin}";
        if (graph.NodeOf(edge.Source) is not { } source || graph.NodeOf(edge.Target) is not { } target)
            return $"{label} joins a node the flow does not hold";
        if (FlowNodeType.Find(source.Type)!.OutputOf(edge.SourcePin) is not { } output)
            return $"{label}: {source.Type} has no output {edge.SourcePin}";
        if (FlowNodeType.Find(target.Type)!.InputOf(edge.TargetPin) is not { Connectable: true } input)
            return $"{label}: {target.Type} has no input {edge.TargetPin} that an edge can reach";
        if (!input.Accepts(output))
            return $"{label} joins an exec pin to a data pin";

        return null;
    }


    // An exec input gathers any number of edges, a data input reads one value
    static string? DuplicateInputProblem(FlowGraph graph)
    {
        var repeated = graph.Edges
            .Where(edge => FlowNodeType.Find(graph.NodeOf(edge.Target)!.Type)!.InputOf(edge.TargetPin) is
                { IsExec: false })
            .GroupBy(edge => (edge.Target, edge.TargetPin))
            .FirstOrDefault(same => same.Count() > 1);

        return repeated is null
            ? null
            : $"input {repeated.Key.TargetPin} of node {repeated.Key.Target} is reached by {repeated.Count()} edges, one at most";
    }
}
