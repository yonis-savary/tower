using App.Domain.Integrations;
using App.Models;
using Cube.Data.Models;
using Faker = Bogus.Faker;

namespace App.Factories;

// Settings as the services write them: the OpenAPI document reads the shape of an integration from one of these
public sealed class IntegrationFactory : ModelFactory<Integration>
{
    protected override IReadOnlyDictionary<string, object?> Definition(Faker faker) =>
        new Dictionary<string, object?>
        {
            ["type"] = IntegrationService.TypeBitbucket,
            ["settings"] = new Dictionary<string, object?>
            {
                ["workspace"] = "team",
                ["email"] = faker.Internet.Email(),
            },
        };
}
