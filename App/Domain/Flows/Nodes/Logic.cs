using System.Text.Json.Nodes;

namespace App.Domain.Flows.Nodes;

public sealed class Logic : FlowFunction
{
    public override string Type => "value.logic";

    public override IReadOnlyList<FlowPin> Inputs =>
    [
        FlowPin.Boolean("a"), FlowPin.Choice("operator", ["and", "or"]), FlowPin.Boolean("b")
    ];

    public override IReadOnlyList<FlowPin> Outputs => [FlowPin.Boolean("result")];


    public override async Task Evaluate(FlowStep step)
    {
        var (a, b) = (await step.Boolean("a"), await step.Boolean("b"));
        step.Output("result", JsonValue.Create(await step.Text("operator") == "or" ? a || b : a && b));
    }


    public override string Describe(FlowStep step) =>
        $"{step.ShownInput("a")} {(step.ReadText("operator") == "or" ? "or" : "and")} {step.ShownInput("b")} → {step.ShownOutput("result")}";
}
