using App.Domain.LiveHandlers;
using App.Models;
using Cube.Data.Models;
using Faker = Bogus.Faker;

namespace App.Factories;

// A handler the controller could have saved: its config and listened events are read back as JSON
public sealed class LiveHandlerFactory : ModelFactory<LiveHandler>
{
    protected override IReadOnlyDictionary<string, object?> Definition(Faker faker) => new Dictionary<string, object?>
    {
        ["language"] = LiveHandlerService.LanguagePython,
        ["source"] = "print('deployed')\n",
        ["config"] = """{"repository": "api"}""",
        ["listen"] = new List<string> { "deploy.*" },
    };
}
