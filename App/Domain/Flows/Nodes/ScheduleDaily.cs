using System.Globalization;

namespace App.Domain.Flows.Nodes;

// Starts the flow at `time` of the application timezone, on the days of the week that are ticked
public sealed class ScheduleDaily : ScheduledTrigger
{
    static readonly IReadOnlyList<(string Pin, DayOfWeek Day)> Days =
    [
        ("monday", DayOfWeek.Monday), ("tuesday", DayOfWeek.Tuesday), ("wednesday", DayOfWeek.Wednesday),
        ("thursday", DayOfWeek.Thursday),
        ("friday", DayOfWeek.Friday), ("saturday", DayOfWeek.Saturday), ("sunday", DayOfWeek.Sunday),
    ];

    public override string Type => "schedule.daily";

    public override IReadOnlyList<FlowPin> Inputs =>
    [
        FlowPin.Setting("time", "09:00"),
        .. Days.Select(day => FlowPin.BooleanSetting(day.Pin, day.Day is not (DayOfWeek.Saturday or DayOfWeek.Sunday)))
    ];


    public override string? ProblemOf(FlowNode node) =>
        TimeOf(node) is null
            ? $"time of node {node.Id} must be a time such as 09:00, got {FlowValues.Text(SettingOf(node, "time"))}"
            : null;


    public override bool IsDue(FlowNode node, DateTime localMinute) =>
        TimeOf(node) is { } time
        && TimeOnly.FromDateTime(localMinute) == time
        && Days.Any(day => day.Day == localMinute.DayOfWeek && FlowValues.Boolean(SettingOf(node, day.Pin)));


    TimeOnly? TimeOf(FlowNode node) =>
        TimeOnly.TryParseExact(
            FlowValues.Text(SettingOf(node, "time")).Trim(),
            ["H:mm", "HH:mm"],
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var time)
            ? time
            : null;
}
