using System.Text.Json.Nodes;

namespace App.Domain.Flows.Nodes;

// Only the value chosen is read
public sealed class Select : FlowFunction
{
    public override string Type => "value.select";

    public override IReadOnlyList<FlowPin> Inputs =>
        [FlowPin.Boolean("condition"), FlowPin.Json("if_true"), FlowPin.Json("if_false")];

    public override IReadOnlyList<FlowPin> Outputs => [FlowPin.Json("value")];


    public override async Task Evaluate(FlowStep step) =>
        step.Output("value", await step.Value(await step.Boolean("condition") ? "if_true" : "if_false"));
}
