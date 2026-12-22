namespace App.Domain.Flows.Nodes;

// Hands its value on unchanged and writes it in the run each time a pin reads it, to follow values while building a flow
public sealed class Debug : FlowFunction
{
    public override string Type => "value.debug";

    public override IReadOnlyList<FlowPin> Inputs => [FlowPin.Json("value")];

    public override IReadOnlyList<FlowPin> Outputs => [FlowPin.Json("value")];


    public override async Task Evaluate(FlowStep step)
    {
        var value = await step.Value("value");
        step.Note(FlowValues.Text(value));
        step.Output("value", value);
    }
}
