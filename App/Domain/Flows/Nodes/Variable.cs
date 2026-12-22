namespace App.Domain.Flows.Nodes;

// Gives the value of a variable of the flow, set when the flow is configured: FlowGraphCheck refuses a name the flow
// does not define
public sealed class Variable : FlowFunction
{
    public override string Type => "value.variable";

    public override IReadOnlyList<FlowPin> Inputs => [FlowPin.Variable("variable")];

    public override IReadOnlyList<FlowPin> Outputs => [FlowPin.Json("value")];


    public override string? ProblemOf(FlowNode node) =>
        FlowValues.Text(node.Inputs.GetValueOrDefault("variable")) == ""
            ? $"variable of node {node.Id} must name a variable of the flow"
            : null;


    public override async Task Evaluate(FlowStep step) =>
        step.Output("value", step.Run.VariableOf(await step.Text("variable")));
}
