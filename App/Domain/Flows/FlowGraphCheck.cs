using System.Text.Json;

namespace App.Domain.Flows;

// Once a graph passes, a run trusts every node, pin and edge it reads
public static class FlowGraphCheck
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
            ?? DuplicateInputProblem(graph);
    }

    public static IReadOnlyList<string> PatternsOf(FlowGraph graph) =>
        [.. graph.Nodes
            .SelectMany(node => FlowNodeType.Find(node.Type) is FlowTrigger trigger ? trigger.PatternsOf(node) : [])
            .Distinct()];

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
                return $"{name} of node {node.Id} must be one of {string.Join(", ", options)}, got {FlowValues.Text(value)}";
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
            .Where(edge => FlowNodeType.Find(graph.NodeOf(edge.Target)!.Type)!.InputOf(edge.TargetPin) is { IsExec: false })
            .GroupBy(edge => (edge.Target, edge.TargetPin))
            .FirstOrDefault(same => same.Count() > 1);

        return repeated is null ? null : $"input {repeated.Key.TargetPin} of node {repeated.Key.Target} is reached by {repeated.Count()} edges, one at most";
    }
}
