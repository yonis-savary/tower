using App.Models;
using App.Sandbox;
using Cube.Data.Models;
using Faker = Bogus.Faker;

namespace App.Factories;

public sealed class LiveHandlerRunFactory : ModelFactory<LiveHandlerRun>
{
    protected override IReadOnlyDictionary<string, object?> Definition(Faker faker) => new Dictionary<string, object?>
    {
        ["status"] = SandboxRun.Succeeded,
        ["next"] = """[{"type": "deploy.checked", "payload": {"ok": true}}]""",
    };
}
