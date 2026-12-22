using App.Models;
using Cube.Data.Models;
using Faker = Bogus.Faker;

namespace App.Factories;

public sealed class FlowFactory : ModelFactory<Flow>
{
    protected override IReadOnlyDictionary<string, object?> Definition(Faker faker) =>
        new Dictionary<string, object?>
        {
            ["graph"] =
                """{"nodes": [{"id": "start", "type": "event.received", "position": {"x": 0, "y": 0}, "inputs": {"pattern": "pr.*"}}], "edges": []}""",
            ["listen"] = new List<object?> { "pr.*" },
        };
}
