using App.Domain.Flows;
using App.Models;
using Cube.Data.Models;
using Faker = Bogus.Faker;

namespace App.Factories;

public sealed class FlowRunFactory : ModelFactory<FlowRun>
{
    protected override IReadOnlyDictionary<string, object?> Definition(Faker faker) =>
        new Dictionary<string, object?>
        {
            ["status"] = FlowRunner.StatusSucceeded,
            ["steps"] =
                """[{"node": "start", "type": "event.received", "next": "then", "message": null, "error": null}]""",
        };
}
