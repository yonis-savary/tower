using System.Text.Json.Nodes;

namespace App.Domain.Flows.Nodes;

public sealed class Text : FlowFunction
{
    public override string Type => "value.text";

    public override IReadOnlyList<FlowPin> Inputs => [FlowPin.Text("template")];

    public override IReadOnlyList<FlowPin> Outputs => [FlowPin.Text("text")];


    public override async Task Evaluate(FlowStep step) =>
        step.Output("text", JsonValue.Create(await step.Text("template")));
}
