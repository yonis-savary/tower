using App.Models;
using Cube.Data.Models;
using Faker = Bogus.Faker;

namespace App.Factories;

public sealed class AccessKeyFactory : ModelFactory<AccessKey>
{
    // Without it the factory would create a beacon, which takes the configuration out of the workspace
    protected override IReadOnlyDictionary<string, object?> Definition(Faker faker) => new Dictionary<string, object?>
    {
        ["beacon"] = null,
        ["listen"] = new List<string> { "*" },
        ["handlers"] = "[]",
    };
}
