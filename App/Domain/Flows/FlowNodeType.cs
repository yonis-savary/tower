using Cube.Data;

namespace App.Domain.Flows;

public enum FlowNodeCategory
{
    Trigger,
    Control,
    Value,
    Action,
}

// Kinds hold no state: one discovered instance serves every node of its kind
public abstract class FlowNodeType
{
    static readonly Lazy<IReadOnlyList<FlowNodeType>> catalog = new(() => [.. Bunch.FromExtends<FlowNodeType>().SortBy(type => type.Type)]);

    public static IReadOnlyList<FlowNodeType> Catalog => catalog.Value;

    public static FlowNodeType? Find(string type) => Catalog.FirstOrDefault(candidate => candidate.Type == type);

    public abstract string Type { get; }

    public abstract FlowNodeCategory Category { get; }

    public virtual IReadOnlyList<FlowPin> Inputs => [];

    public virtual IReadOnlyList<FlowPin> Outputs => [];

    public FlowPin? InputOf(string name) => Inputs.FirstOrDefault(pin => pin.Name == name);

    public FlowPin? OutputOf(string name) => Outputs.FirstOrDefault(pin => pin.Name == name);

    public FlowPin? SecretPin => Inputs.FirstOrDefault(pin => pin.Type == FlowPinType.Secret);

    public string? SecretNameOf(FlowNode node) =>
        SecretPin is { } pin && FlowValues.Text(node.Inputs.GetValueOrDefault(pin.Name)) is { Length: > 0 } name ? name : null;

    public virtual string? ProblemOf(FlowNode node) => null;
}

public abstract class FlowFunction : FlowNodeType
{
    public override FlowNodeCategory Category => FlowNodeCategory.Value;

    public abstract Task Evaluate(FlowStep step);
}

// Execute answers the exec output the run goes on from, null to stop there
public abstract class FlowAction : FlowNodeType
{
    public const string In = "exec";
    public const string Then = "then";

    public override FlowNodeCategory Category => FlowNodeCategory.Action;

    public override IReadOnlyList<FlowPin> Inputs => [FlowPin.Exec(In), .. DataInputs];

    public override IReadOnlyList<FlowPin> Outputs => [.. ExecOutputs.Select(FlowPin.Exec), .. DataOutputs];

    protected virtual IReadOnlyList<FlowPin> DataInputs => [];

    protected virtual IReadOnlyList<FlowPin> DataOutputs => [];

    protected virtual IReadOnlyList<string> ExecOutputs => [Then];

    public abstract Task<string?> Execute(FlowStep step);
}

public abstract class FlowTrigger : FlowNodeType
{
    public override FlowNodeCategory Category => FlowNodeCategory.Trigger;

    public abstract FlowSignalKind SignalKind { get; }

    public virtual bool Answers(FlowNode node, FlowSignal signal) => signal.Kind == SignalKind && signal.Node == node.Id;

    // The event types the node answers: they decide which flows an event of the workspace runs
    public virtual IReadOnlyList<string> PatternsOf(FlowNode node) => [];

    public abstract string Start(FlowStep step);
}
