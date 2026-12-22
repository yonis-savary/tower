using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Cube.Data;

namespace App.Domain.Flows.Nodes;

// `date` empty is now; a date without an offset is read in the application timezone. `format` is a .NET custom format
// (yyyy-MM-dd HH:mm), empty for ISO 8601
public sealed class DateOperation : FlowFunction
{
    static readonly IReadOnlyDictionary<string, Func<DateTimeOffset, double, DateTimeOffset>> Shifts =
        new Dictionary<string, Func<DateTimeOffset, double, DateTimeOffset>>
        {
            ["minutes"] = (date, amount) => date.AddMinutes(amount),
            ["hours"] = (date, amount) => date.AddHours(amount),
            ["days"] = (date, amount) => date.AddDays(amount),
        };

    public override string Type => "value.date";

    public override IReadOnlyList<FlowPin> Inputs =>
    [
        FlowPin.Text("date"), FlowPin.Number("shift"), FlowPin.Choice("unit", [.. Shifts.Keys]),
        FlowPin.Setting("format")
    ];

    public override IReadOnlyList<FlowPin> Outputs => [FlowPin.Text("date"), FlowPin.Number("timestamp")];


    public override async Task Evaluate(FlowStep step)
    {
        var dates = DateTimeConfiguration.Resolve();
        var given = (await step.Text("date")).Trim();
        var shift = FlowValues.Number(await step.Value("shift"))
                    ?? throw new FlowNodeFailure($"shift of node {step.Node.Id} must be a number");

        var date = given == ""
            ? dates.Now()
            : ParsedIn(given, dates) ?? throw new FlowNodeFailure(
                $"date of node {step.Node.Id} must be a date such as 2026-12-08 09:00, got {given}");
        var shifted = dates.ToApplicationTime(Shifts[await step.Text("unit")](date, shift));
        var format = await step.Text("format");

        string text;
        try
        {
            text = shifted.ToString(
                format == "" ? DateTimeConfiguration.Rfc3339Format : format,
                CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            throw new FlowNodeFailure($"format of node {step.Node.Id} is not a date format, got {format}");
        }

        step.Output("date", JsonValue.Create(text));
        step.Output("timestamp", JsonValue.Create(shifted.ToUnixTimeSeconds()));
    }


    // The regex tells an ISO 8601 offset or a Z at the end
    static DateTimeOffset? ParsedIn(string text, DateTimeConfiguration dates)
    {
        if (Regex.IsMatch(text, @"(Z|[+-]\d{2}:?\d{2})$"))
            return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var withOffset)
                ? withOffset
                : null;

        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)
            ? new DateTimeOffset(local, dates.TimeZone.GetUtcOffset(local))
            : null;
    }
}
