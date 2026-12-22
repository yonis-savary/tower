using System.Text.Json.Nodes;
using App.Domain.AccessKeys;

namespace App.Domain.Flows.Nodes;

// `pattern` lists event patterns separated by spaces or commas, with * and ? as everywhere in Tower
public sealed class EventReceived : FlowTrigger
{
    public override string Type => "event.received";

    public override IReadOnlyList<FlowPin> Inputs => [FlowPin.Setting("pattern", "*")];

    public override IReadOnlyList<FlowPin> Outputs =>
        [FlowPin.Exec(FlowAction.Then), FlowPin.Text("event"), FlowPin.Json("payload")];

    public override FlowSignalKind SignalKind => FlowSignalKind.Event;


    // A test run aimed at this node sends it the event it was given, whatever its patterns
    public override bool Answers(FlowNode node, FlowSignal signal) =>
        signal.Kind == FlowSignalKind.Event && (signal.Node == node.Id || (signal.Node is null
                                                                           && PatternsOf(node)
                                                                               .Any(pattern => AccessKeyService.Matches(
                                                                                   pattern,
                                                                                   signal.Name))));


    public override string? ProblemOf(FlowNode node) =>
        PatternsOf(node).Count == 0 ? $"node {node.Id} ({Type}) must listen to at least one event pattern" : null;


    public override IReadOnlyList<string> PatternsOf(FlowNode node) =>
        FlowValues.Text(node.Inputs.GetValueOrDefault("pattern") ?? InputOf("pattern")!.Default)
            .Split([' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);


    public override string Start(FlowStep step)
    {
        step.Output("event", JsonValue.Create(step.Run.Event));
        step.Output("payload", step.Run.Payload.DeepClone());
        return FlowAction.Then;
    }
}
