using App.Models;
using Cube.Data.Models;
using Faker = Bogus.Faker;

namespace App.Factories;

public sealed class WebhookFactory : ModelFactory<Webhook>
{
    // Without it the factory would create a beacon, which takes the webhook out of the workspace
    protected override IReadOnlyDictionary<string, object?> Definition(Faker faker) => new Dictionary<string, object?>
    {
        ["beacon"] = null,
        ["events"] = new List<string> { "deploy.finished" },
    };
}
