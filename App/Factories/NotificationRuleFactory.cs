using App.Models;
using Cube.Data.Models;
using Faker = Bogus.Faker;

namespace App.Factories;

public sealed class NotificationRuleFactory : ModelFactory<NotificationRule>
{
    protected override IReadOnlyDictionary<string, object?> Definition(Faker faker) => new Dictionary<string, object?>
    {
        ["listen"] = new List<string> { "pr.*" },
    };
}
