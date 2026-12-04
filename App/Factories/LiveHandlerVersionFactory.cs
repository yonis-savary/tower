using App.Domain.LiveHandlers;
using App.Models;
using Cube.Data.Models;
using Faker = Bogus.Faker;

namespace App.Factories;

public sealed class LiveHandlerVersionFactory : ModelFactory<LiveHandlerVersion>
{
    protected override IReadOnlyDictionary<string, object?> Definition(Faker faker) => new Dictionary<string, object?>
    {
        ["language"] = LiveHandlerService.LanguagePython,
        ["source"] = "print('deployed')\n",
        ["config"] = """{"repository": "api"}""",
        ["listen"] = new List<string> { "deploy.*" },
    };
}
