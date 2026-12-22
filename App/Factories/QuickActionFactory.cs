using App.Models;
using Cube.Data.Models;
using Faker = Bogus.Faker;

namespace App.Factories;

// A payload with parameters: the OpenAPI document reads the shape of a quick action from one of these
public sealed class QuickActionFactory : ModelFactory<QuickAction>
{
    protected override IReadOnlyDictionary<string, object?> Definition(Faker faker) =>
        new Dictionary<string, object?>
        {
            ["name"] = "Deploy",
            ["type"] = "deploy.start",
            ["payload"] = """{"env": "{{env=prod}}", "ticket": {{ticket}}}""",
        };
}
