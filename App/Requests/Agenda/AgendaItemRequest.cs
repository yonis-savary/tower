using App.Domain.Agenda;
using App.Requests.Rules;
using Cube.Data;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Agenda;

public class AgendaItemRequest : Request
{
    public const int MaxParticipants = 50;


    public override Rule GetRules() =>
        Param.Object(FieldRules())
            .WithCondition(
                values => values is not IReadOnlyDictionary<string, object?> item
                          || item.GetValueOrDefault("starts_at") is not string startsAt
                          || item.GetValueOrDefault("ends_at") is not string endsAt
                          || Instant.ToUniversalTime(startsAt) < Instant.ToUniversalTime(endsAt),
                "{key} must end after it starts")
            .WithCondition(
                values => values is not IReadOnlyDictionary<string, object?> item
                          || item.GetValueOrDefault("starts_at") is not string startsAt
                          || (item.GetValueOrDefault("recurrence") as IReadOnlyDictionary<string, object?>)
                          ?.GetValueOrDefault("until") is not string until
                          || string.CompareOrdinal(
                              DateTimeConfiguration.Resolve()
                                  .ToApplicationTime(Instant.ToUniversalTime(startsAt))
                                  .ToString("yyyy-MM-dd"),
                              until) <= 0,
                "{key} must repeat until a day after it starts");


    protected virtual Dictionary<string, Rule> FieldRules() =>
        new()
        {
            ["title"] = Param.String()
                .WithValueCondition(
                    title => ((string)title!).Length is > 0 and <= 255,
                    "{key} must contain between 1 and 255 characters"),
            ["description"] = Param.String(nullable: true)
                .WithValueCondition(
                    description => ((string)description!).Length <= 20000,
                    "{key} must contain at most 20000 characters")
                .Optional(),
            // RFC 3339 with its offset, or yyyy-MM-dd HH:mm:ss in the application timezone
            ["starts_at"] = Param.Datetime(),
            ["ends_at"] = Param.Datetime(),
            ["all_day"] = Param.Boolean().Optional(),
            ["link"] = WebAddress.Param(nullable: true).Optional(),
            ["color"] = HexColor.Param().Optional(),
            ["participants"] = Param.Array(Param.Integer())
                .WithValueCondition(
                    participants => ((IEnumerable<object?>)participants!).Count() <= MaxParticipants,
                    $"{{key}} must list at most {MaxParticipants} users")
                .Optional(),
            // Null or left out: the item happens once
            ["recurrence"] = Param.Object(
                    new()
                    {
                        ["frequency"] = Param.String().InArray(Recurrence.Frequencies),
                        ["interval"] = Param.Integer(nullable: true)
                            .IsBetween(1L, Recurrence.MaxInterval)
                            .Optional(),
                        ["weekdays"] = Param.Array(Param.Integer().IsBetween(1L, 7L), nullable: true).Optional(),
                        ["until"] = Param.Date(nullable: true).Optional(),
                    },
                    nullable: true)
                .Optional(),
        };


    public AgendaItemData Data(DateTimeConfiguration dates) =>
        AgendaItemData.FromValidated((IReadOnlyDictionary<string, object?>)Validated()!, dates);


    // The day of a listed occurrence, and what a change made from it concerns: that occurrence alone by default, the
    // whole item without one
    protected static Dictionary<string, Rule> OccurrenceRules() =>
        new()
        {
            ["occurrence"] = Param.Date(nullable: true).Optional(),
            ["scope"] = Param.String(nullable: true)
                .InArray(AgendaService.Scopes)
                .Optional(),
        };


    public static DateOnly? OccurrenceOf(Request request) =>
        request.Validated<string>("occurrence") is { } day ? DateOnly.ParseExact(day, "yyyy-MM-dd") : null;


    public static string ScopeOf(Request request) =>
        request.Validated<string>("scope")
        ?? (OccurrenceOf(request) is null ? AgendaService.ScopeSeries : AgendaService.ScopeOccurrence);
}
