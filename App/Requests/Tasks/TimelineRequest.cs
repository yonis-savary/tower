using System.Globalization;
using Cube.Data;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Tasks;

// A period of whole days, both included, in the application timezone
public sealed class TimelineRequest : Request
{
    public const int MaxDays = 92;


    public override Rule GetRules() =>
        Param.Object(
                new()
                {
                    ["from"] = Param.Date(),
                    ["to"] = Param.Date(),
                })
            .WithCondition(
                values => values is IReadOnlyDictionary<string, object?> period
                          && IsRange(Day(period["from"]), Day(period["to"])),
                $"{{key}} must give a `to` on or after `from`, at most {MaxDays} days later");


    // The first moment of the period, in UTC
    public DateTime Start(DateTimeConfiguration dates) => UtcMidnightOf(Day(Validated<string>("from")), dates);


    // The moment right after the period, in UTC
    public DateTime End(DateTimeConfiguration dates) => UtcMidnightOf(Day(Validated<string>("to")).AddDays(1), dates);


    static bool IsRange(DateOnly from, DateOnly to) => from <= to && from.AddDays(MaxDays) >= to;


    static DateOnly Day(object? value) =>
        DateOnly.ParseExact((string)value!, "yyyy-MM-dd", CultureInfo.InvariantCulture);


    static DateTime UtcMidnightOf(DateOnly day, DateTimeConfiguration dates) =>
        dates.ToUniversalTime(day.ToDateTime(TimeOnly.MinValue));
}
