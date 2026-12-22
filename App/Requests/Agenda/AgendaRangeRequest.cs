using System.Text.RegularExpressions;
using App.Requests.Rules;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Agenda;

// [from, to), RFC 3339 with their offset or yyyy-MM-dd HH:mm:ss in the application timezone
public partial class AgendaRangeRequest : Request
{
    public const int MaxDays = 62;


    public override Rule GetRules() =>
        Param.Object(FieldRules())
            .WithCondition(
                values => values is not IReadOnlyDictionary<string, object?> range
                          || range.GetValueOrDefault("from") is not string from
                          || range.GetValueOrDefault("to") is not string to
                          || IsRange(Instant.ToUniversalTime(from), Instant.ToUniversalTime(to)),
                $"{{key}} must give a `to` after `from`, at most {MaxDays} days later");


    protected virtual Dictionary<string, Rule> FieldRules() =>
        new()
        {
            ["from"] = Param.Datetime(),
            ["to"] = Param.Datetime(),
            ["workspaces"] = IdList("workspace"),
        };


    // A comma-separated list: the generated client would repeat the key of an array
    protected static Param IdList(string of) =>
        Param.String()
            .WithValueCondition(
                ids => IdsPattern().IsMatch((string)ids!),
                $"{{key}} must list {of} ids separated by commas, got {{value}}")
            .Optional();


    static bool IsRange(DateTime from, DateTime to) => from < to && from.AddDays(MaxDays) >= to;


    public DateTime From() => Instant.ToUniversalTime(Validated<string>("from")!);


    public DateTime To() => Instant.ToUniversalTime(Validated<string>("to")!);


    public IReadOnlyList<long>? Workspaces() => Ids("workspaces");


    protected IReadOnlyList<long>? Ids(string key) =>
        Validated<string>(key) is { } ids
            ?
            [
                .. ids.Split(',')
                    .Select(long.Parse)
                    .Distinct()
            ]
            : null;


    [GeneratedRegex(@"^\d+(,\d+){0,49}$")]
    private static partial Regex IdsPattern();
}
