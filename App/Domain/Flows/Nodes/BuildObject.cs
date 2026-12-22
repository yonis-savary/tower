using System.Text.Json.Nodes;

namespace App.Domain.Flows.Nodes;

// Puts up to four values in `base` under their key: a key left empty adds nothing, a key `base` holds is replaced
public sealed class BuildObject : FlowFunction
{
    const int Fields = 4;

    public override string Type => "value.object";

    public override IReadOnlyList<FlowPin> Inputs =>
    [
        FlowPin.Json("base", new JsonObject()),
        .. Enumerable.Range(1, Fields)
            .SelectMany(index => new[] { FlowPin.Setting($"key_{index}"), FlowPin.Json($"value_{index}") })
    ];

    public override IReadOnlyList<FlowPin> Outputs => [FlowPin.Json("object")];


    public override async Task Evaluate(FlowStep step)
    {
        var built = await step.Value("base") as JsonObject ?? [];
        for (var index = 1; index <= Fields; index++)
        {
            if (await step.Text($"key_{index}") is not { Length: > 0 } key)
                continue;

            built[key] = await step.Value($"value_{index}");
        }

        step.Output("object", built);
    }
}
