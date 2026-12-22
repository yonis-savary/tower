namespace App.Domain.Flows.Nodes;

// Starts the flow every `every` minutes, hours or days, aligned on the clock of the application timezone
public sealed class ScheduleTick : ScheduledTrigger
{
    static readonly IReadOnlyDictionary<string, int> UnitMinutes = new Dictionary<string, int>
    {
        ["minutes"] = 1,
        ["hours"] = 60,
        ["days"] = 1440,
    };

    public override string Type => "schedule.tick";

    public override IReadOnlyList<FlowPin> Inputs =>
        [FlowPin.NumberSetting("every", 15), FlowPin.Choice("unit", [.. UnitMinutes.Keys])];


    public override string? ProblemOf(FlowNode node) =>
        PeriodOf(node) is null
            ? $"every of node {node.Id} must be a whole number from 1 to 1000, got {FlowValues.Text(node.Inputs.GetValueOrDefault("every"))}"
            : null;


    public override bool IsDue(FlowNode node, DateTime localMinute) =>
        PeriodOf(node) is { } period && (long)(localMinute - DateTime.UnixEpoch).TotalMinutes % period == 0;


    long? PeriodOf(FlowNode node)
    {
        var every = FlowValues.Number(SettingOf(node, "every"));
        if (every is not (>= 1 and <= 1000) || every % 1 != 0 || !UnitMinutes.TryGetValue(
                FlowValues.Text(SettingOf(node, "unit")),
                out var minutes))
            return null;

        return (long)every * minutes;
    }
}
