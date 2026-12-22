using App.Models;
using Cube.Data.Models;
using Faker = Bogus.Faker;

namespace App.Factories;

// A valid rule: the OpenAPI document reads the shape of an item, its recurrence included, from one of these
public sealed class AgendaItemFactory : ModelFactory<AgendaItem>
{
    protected override IReadOnlyDictionary<string, object?> Definition(Faker faker) =>
        new Dictionary<string, object?>
        {
            ["title"] = "Standup",
            ["starts_at"] = new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc),
            ["ends_at"] = new DateTime(2026, 11, 30, 8, 15, 0, DateTimeKind.Utc),
            ["link"] = "https://meet.example.com/standup",
            ["color"] = "#22c55e",
            ["recurrence"] = "weekly",
            ["recurrence_interval"] = 1L,
            ["recurrence_weekdays"] = "1,3",
            ["recurrence_until"] = new DateOnly(2026, 12, 31),
        };
}
