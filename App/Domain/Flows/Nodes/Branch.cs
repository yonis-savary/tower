namespace App.Domain.Flows.Nodes;

public sealed class Branch : FlowAction
{
    public override string Type => "flow.branch";

    public override FlowNodeCategory Category => FlowNodeCategory.Control;

    protected override IReadOnlyList<FlowPin> DataInputs => [FlowPin.Boolean("condition")];

    protected override IReadOnlyList<string> ExecOutputs => ["true", "false"];


    public override async Task<string?> Execute(FlowStep step) => await step.Boolean("condition") ? "true" : "false";
}
