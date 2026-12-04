using App.Models;
using Cube.Data.Models;
using Faker = Bogus.Faker;

namespace App.Factories;

// A list of patterns in receive_workspace: the OpenAPI document reads the shape of a beacon from one of these
public sealed class BeaconFactory : ModelFactory<Beacon>
{
    protected override IReadOnlyDictionary<string, object?> Definition(Faker faker) => new Dictionary<string, object?>
    {
        ["receive_workspace"] = new List<string> { "test.b" },
        ["emit_to_workspace"] = false,
    };
}
