using App.Requests.Rules;
using Cube.Data;

namespace App.Domain.Agenda;

// The values of an item, its dates in UTC
public sealed record AgendaItemData(
    string Title,
    string Description,
    DateTime StartsAt,
    DateTime EndsAt,
    bool AllDay,
    string? Link,
    string? Color,
    IReadOnlyList<long> Participants,
    Recurrence? Recurrence = null)
{
    public static AgendaItemData FromValidated(
        IReadOnlyDictionary<string, object?> validated,
        DateTimeConfiguration dates)
    {
        var link = ((string?)validated.GetValueOrDefault("link"))?.Trim();
        var startsAt = Instant.ToUniversalTime((string)validated["starts_at"]!);

        return new AgendaItemData(
            ((string)validated["title"]!).Trim(),
            ((string?)validated.GetValueOrDefault("description"))?.Trim() ?? "",
            startsAt,
            Instant.ToUniversalTime((string)validated["ends_at"]!),
            validated.GetValueOrDefault("all_day") is true,
            string.IsNullOrEmpty(link) ? null : link,
            ((string?)validated.GetValueOrDefault("color"))?.ToLowerInvariant(),
            [
                .. (validated.GetValueOrDefault("participants") as IEnumerable<object?> ?? []).Select(Convert.ToInt64)
                .Distinct()
            ],
            Recurrence.FromValidated(
                validated.GetValueOrDefault("recurrence") as IReadOnlyDictionary<string, object?>,
                dates.ToApplicationTime(startsAt).DateTime));
    }
}
