using System.Text.Json.Nodes;

namespace App.Domain.Flows.Nodes;

public sealed class Not : FlowFunction
{
    public override string Type => "value.not";

    public override IReadOnlyList<FlowPin> Inputs => [FlowPin.Boolean("value")];

    public override IReadOnlyList<FlowPin> Outputs => [FlowPin.Boolean("result")];


    public override async Task Evaluate(FlowStep step) =>
        step.Output(
            "result",
            JsonValue.Create(!await step.Boolean("value")));


    public override string Describe(FlowStep step) => $"not {step.ShownInput("value")} → {step.ShownOutput("result")}";
}
