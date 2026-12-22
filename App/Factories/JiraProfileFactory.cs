using App.Models;
using Cube.Data.Models;
using Faker = Bogus.Faker;

namespace App.Factories;

// Columns as the sync writes them: the OpenAPI document reads the shape of a profile from one of these
public sealed class JiraProfileFactory : ModelFactory<JiraProfile>
{
    protected override IReadOnlyDictionary<string, object?> Definition(Faker faker) =>
        new Dictionary<string, object?>
        {
            ["name"] = "Billing team",
            ["board_name"] = "PLAT board",
            ["jql"] = "component = Billing",
            ["columns"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["name"] = "In Review",
                    ["statuses"] = new List<object?>
                    {
                        "10002",
                        "10007",
                    },
                },
            },
            ["done_statuses"] = new List<object?> { "10007" },
        };
}
