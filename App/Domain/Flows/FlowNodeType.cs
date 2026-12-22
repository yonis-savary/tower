using Cube.Core;
using Cube.Data;

namespace App.Domain.Flows;

public enum FlowNodeCategory
{
    Trigger,
    Control,
    Value,
    Action,
    Tower,
}

// Kinds of nodes described by data, such as one per MCP tool: the family builds them, discovery does not
public interface IFlowNodeFamily
{
    IReadOnlyList<FlowNodeType> Types { get; }
}

// Kinds hold no state: one discovered instance serves every node of its kind. A kind built from data takes it in its
// constructor, and comes from its family
public abstract class FlowNodeType
{
    static readonly Lazy<IReadOnlyDictionary<string, FlowNodeType>> discovered = new(() =>
        Autoloader.ClassesThatExtends<FlowNodeType>()
            .Where(type => type.GetConstructor(System.Type.EmptyTypes) is not null)
            .Select(type => (FlowNodeType)Activator.CreateInstance(type)!)
            .ToDictionary(kind => kind.Type));

    static readonly Lazy<IReadOnlyList<IFlowNodeFamily>> families = new(() =>
        [.. Bunch.FromImplements<IFlowNodeFamily>()]);

    // A family is read again each time: its data may not be ready when the catalog is first asked for
    public static IReadOnlyList<FlowNodeType> Catalog =>
    [
        .. discovered.Value.Values.Concat(families.Value.SelectMany(family => family.Types))
            .OrderBy(kind => kind.Type, StringComparer.Ordinal)
    ];


    public static FlowNodeType? Find(string type) =>
        discovered.Value.GetValueOrDefault(type) ?? families.Value.SelectMany(family => family.Types)
            .FirstOrDefault(kind => kind.Type == type);


    public abstract string Type { get; }

    public abstract FlowNodeCategory Category { get; }

    // A kind built from data names itself: the frontend has no label for it
    public virtual string? Title => null;

    public virtual string? Description => null;

    public virtual IReadOnlyList<FlowPin> Inputs => [];

    public virtual IReadOnlyList<FlowPin> Outputs => [];


    public FlowPin? InputOf(string name) => Inputs.FirstOrDefault(pin => pin.Name == name);


    public FlowPin? OutputOf(string name) => Outputs.FirstOrDefault(pin => pin.Name == name);


    public FlowPin? SecretPin => Inputs.FirstOrDefault(pin => pin.Type == FlowPinType.Secret);


    public string? SecretNameOf(FlowNode node) =>
        SecretPin is { } pin && FlowValues.Text(node.Inputs.GetValueOrDefault(pin.Name)) is { Length: > 0 } name
            ? name
            : null;


    public virtual string? ProblemOf(FlowNode node) => null;


    public virtual string Describe(FlowStep step)
    {
        var read = Inputs.Where(pin => step.Read.ContainsKey(pin.Name))
            .Select(pin => $"{pin.Name}={step.ShownInput(pin.Name)}");
        var written = Outputs.Where(pin => step.Written.ContainsKey(pin.Name))
            .Select(pin => $"{pin.Name}={step.ShownOutput(pin.Name)}");
        return written.Any()
            ? $"{string.Join(", ", read)} → {string.Join(", ", written)}".TrimStart()
            : string.Join(", ", read);
    }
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


    public virtual bool Answers(FlowNode node, FlowSignal signal) =>
        signal.Kind == SignalKind && signal.Node == node.Id;


    // The event types the node answers: they decide which flows an event of the workspace runs
    public virtual IReadOnlyList<string> PatternsOf(FlowNode node) => [];


    public abstract string Start(FlowStep step);
}
