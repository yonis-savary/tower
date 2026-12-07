using System.Text.Json.Nodes;

namespace App.Domain.Flows.Nodes;

// Starts the flow every `every` minutes, hours or days, aligned on the clock of the application timezone: no event
// is sent, the run alone is recorded
public sealed class ScheduleTick : FlowTrigger
{
    public const string TypeName = "schedule.tick";

    static readonly IReadOnlyDictionary<string, int> UnitMinutes = new Dictionary<string, int> { ["minutes"] = 1, ["hours"] = 60, ["days"] = 1440 };

    public override string Type => TypeName;

    public override FlowSignalKind SignalKind => FlowSignalKind.Schedule;

    public override IReadOnlyList<FlowPin> Inputs => [FlowPin.NumberSetting("every", 15), FlowPin.Choice("unit", [.. UnitMinutes.Keys])];

    public override IReadOnlyList<FlowPin> Outputs => [FlowPin.Exec(FlowAction.Then), FlowPin.Text("at")];

    public override string? ProblemOf(FlowNode node) =>
        PeriodOf(node) is null ? $"every of node {node.Id} must be a whole number from 1 to 1000, got {FlowValues.Text(node.Inputs.GetValueOrDefault("every"))}" : null;

    // `localMinute` is a minute of the application timezone
    public bool IsDue(FlowNode node, DateTime localMinute) =>
        PeriodOf(node) is { } period && (long)(localMinute - DateTime.UnixEpoch).TotalMinutes % period == 0;

    public override string Start(FlowStep step)
    {
        step.Output("at", step.Run.Payload["at"]?.DeepClone());
        return FlowAction.Then;
    }

    long? PeriodOf(FlowNode node)
    {
        var every = FlowValues.Number(node.Inputs.GetValueOrDefault("every") ?? InputOf("every")!.Default);
        var unit = FlowValues.Text(node.Inputs.GetValueOrDefault("unit") ?? InputOf("unit")!.Default);
        if (every is not (>= 1 and <= 1000) || every % 1 != 0 || !UnitMinutes.TryGetValue(unit, out var minutes))
            return null;

        return (long)every * minutes;
    }
}
