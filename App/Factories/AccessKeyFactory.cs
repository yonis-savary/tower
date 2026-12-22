using App.Models;
using Cube.Data.Models;
using Faker = Bogus.Faker;

namespace App.Factories;

public sealed class AccessKeyFactory : ModelFactory<AccessKey>
{
    protected override IReadOnlyDictionary<string, object?> Definition(Faker faker) =>
        new Dictionary<string, object?>
        {
            ["listen"] = new List<string> { "*" },
            ["handlers"] = "[]",
        };
}
