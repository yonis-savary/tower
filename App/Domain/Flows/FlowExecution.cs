using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using App.Domain.Events;
using App.Domain.Notifications;
using App.Helpers;
using App.Infrastructure.Sandbox;
using App.Infrastructure.Security;
using App.Models;

namespace App.Domain.Flows;

public sealed record FlowRunStep(
    string Node,
    string Type,
    string? Next,
    string? Message,
    string? Error,
    long DurationMs,
    string? Debug = null);

public sealed class FlowNodeFailure(string message) : Exception(message);

// A data pin wired to a function recomputes it on every read; wired to an action, it reads what the action last set
public sealed class FlowExecution(
    Flow flow,
    Workspace workspace,
    FlowSignal signal,
    bool manual,
    FlowGraph graph,
    EventService events,
    PushService push,
    SandboxClient sandbox,
    ApiTokenService tokens,
    IReadOnlyDictionary<string, string> secrets)
{
    public const int MaxSteps = 100;
    public const string Masked = "••••";
    public const int MaxStepTextLength = 16384;

    readonly Dictionary<(string Node, string Pin), JsonNode?> outputs = [];
    readonly List<FlowRunStep> steps = [];
    readonly HashSet<string> evaluating = [];
    readonly JsonElement payloadElement = FlowValues.Element(signal.Payload);

    readonly Dictionary<string, string> placeholderValues = new Dictionary<string, string>
        {
            ["event"] = signal.Name,
            ["workspace"] = workspace.Name,
            ["payload"] = JsonPayload.Of(signal.Payload),
        }.Concat(
            graph.Variables.Select(variable => KeyValuePair.Create(
                VariablePrefix + variable.Name,
                FlowValues.Text(variable.Value))))
        .ToDictionary();

    public const string VariablePrefix = "var.";

    public Flow Flow => flow;

    public Workspace Workspace => workspace;

    public FlowSignal Signal => signal;

    public string Event => signal.Name;

    public JsonObject Payload => signal.Payload;

    public History? Line => signal.Line;

    // A test run from the editor: the actions say what they would do, and do nothing
    public bool Manual => manual;

    public EventService Events => events;

    public PushService Push => push;

    public SandboxClient Sandbox => sandbox;

    public ApiTokenService Tokens => tokens;

    public IReadOnlyList<FlowRunStep> Steps => steps;


    public async Task<bool> Run(FlowNode start, FlowTrigger trigger)
    {
        var step = new FlowStep(this, start);
        var clock = Stopwatch.StartNew();
        var next = trigger.Start(step);
        Record(step, trigger, next, null, clock);

        try
        {
            await Follow(start, next);
            return true;
        }
        catch (FlowNodeFailure)
        {
            return false;
        }
    }


    public bool IsConnected(FlowNode node, string pin) => graph.EdgeInto(node.Id, pin) is not null;


    public async Task<JsonNode?> ValueOf(FlowNode node, FlowPin pin)
    {
        if (!pin.Connectable || graph.EdgeInto(node.Id, pin.Name) is not { } edge)
            return Inline(node, pin);

        var source = graph.NodeOf(edge.Source)!;
        if (FlowNodeType.Find(source.Type) is FlowFunction function)
            await Evaluate(source, function);

        return outputs.GetValueOrDefault((source.Id, edge.SourcePin))?.DeepClone();
    }


    // FlowGraphCheck refused a graph naming a variable it does not define: only a graph saved before the check could
    public JsonNode? VariableOf(string name) =>
        graph.VariableOf(name) is { } variable
            ? variable.Value?.DeepClone()
            : throw new FlowNodeFailure($"the variable \"{name}\" does not exist");


    public void SetOutput(FlowNode node, string pin, JsonNode? value) => outputs[(node.Id, pin)] = Masking(value);


    public string? SecretOf(FlowNode node)
    {
        if (FlowNodeType.Find(node.Type)!.SecretNameOf(node) is not { } name)
            return null;

        return secrets.TryGetValue(name, out var value)
            ? value
            : throw new FlowNodeFailure($"the secret \"{name}\" does not exist");
    }


    // A server or a script may answer with the secret it received: what a run keeps never holds one
    public string Mask(string text) =>
        secrets.Values.Where(value => value != "")
            .Aggregate(text, (masked, value) => masked.Replace(value, Masked, StringComparison.Ordinal));


    JsonNode? Masking(JsonNode? value) =>
        value switch
        {
            _ when secrets.Count == 0 => value,
            JsonValue scalar when scalar.GetValueKind() == JsonValueKind.String => JsonValue.Create(
                Mask(scalar.GetValue<string>())),
            JsonObject values => new JsonObject(
                values.Select(entry => KeyValuePair.Create(entry.Key, Masking(entry.Value)))),
            JsonArray list => new JsonArray([.. list.Select(Masking)]),
            _ => value?.DeepClone(),
        };


    void Record(FlowStep step, FlowNodeType kind, string? next, string? error, Stopwatch clock) =>
        steps.Add(
            new FlowRunStep(
                step.Node.Id,
                step.Node.Type,
                next,
                Kept(step.Message),
                Kept(error),
                clock.ElapsedMilliseconds,
                step.Node.Debug ? Kept(kind.Describe(step)) : null));


    // Masked before it is cut, so that a cut never leaves part of a secret; a webhook payload may weigh 1 MiB
    string? Kept(string? text)
    {
        if (text is null)
            return null;

        var masked = Mask(text);
        return masked.Length > MaxStepTextLength ? masked[..MaxStepTextLength] + "…" : masked;
    }


    async Task Follow(FlowNode node, string? pin)
    {
        if (pin is null)
            return;

        foreach (var edge in graph.EdgesFrom(node.Id, pin))
        {
            var target = graph.NodeOf(edge.Target)!;
            if (FlowNodeType.Find(target.Type) is FlowAction action)
                await Follow(target, await Execute(target, action));
        }
    }


    async Task<string?> Execute(FlowNode node, FlowAction action)
    {
        var step = new FlowStep(this, node);
        var clock = Stopwatch.StartNew();
        try
        {
            if (steps.Count >= MaxSteps)
                throw new FlowNodeFailure($"the run stopped after {MaxSteps} steps: an exec edge may loop back");

            var next = await action.Execute(step);
            Record(step, action, next, null, clock);
            return next;
        }
        catch (FlowNodeFailure failure)
        {
            Record(step, action, null, failure.Message, clock);
            throw;
        }
    }


    async Task Evaluate(FlowNode node, FlowFunction function)
    {
        if (!evaluating.Add(node.Id))
            throw new FlowNodeFailure($"node {node.Id} reads its own output through a loop of data edges");

        try
        {
            var step = new FlowStep(this, node);
            var clock = Stopwatch.StartNew();
            await function.Evaluate(step);
            // A function that notes something, or in debug, is traced like an action: it shows in the run where it was read
            if (step.Message is not null || node.Debug)
                Record(step, function, null, null, clock);
        }
        finally
        {
            evaluating.Remove(node.Id);
        }
    }


    // The strings of an inline value are templates on the event: {event}, {workspace}, {payload.author.name}, the
    // variables of the flow ({var.name}), and {secret} on a node naming a secret. Only inline values are rendered, so a payload cannot ask for the secret
    JsonNode? Inline(FlowNode node, FlowPin pin)
    {
        var value = node.Inputs.TryGetValue(pin.Name, out var given) ? given : pin.Default;
        if (!pin.Connectable)
            return value?.DeepClone();

        var values = SecretOf(node) is { } secret
            ? new Dictionary<string, string>(placeholderValues) { [FlowPin.SecretName] = secret }
            : placeholderValues;
        return Rendered(value, values);
    }


    JsonNode? Rendered(JsonNode? value, IReadOnlyDictionary<string, string> values) =>
        value switch
        {
            JsonValue scalar when scalar.GetValueKind() == JsonValueKind.String =>
                JsonValue.Create(EventPlaceholders.Render(scalar.GetValue<string>(), values, payloadElement)),
            JsonObject entries => new JsonObject(
                entries.Select(entry => KeyValuePair.Create(entry.Key, Rendered(entry.Value, values)))),
            JsonArray list => new JsonArray([.. list.Select(item => Rendered(item, values))]),
            _ => value?.DeepClone(),
        };
}

public sealed class FlowStep(FlowExecution run, FlowNode node)
{
    public FlowExecution Run => run;

    public FlowNode Node => node;

    readonly Dictionary<string, JsonNode?> read = [];
    readonly Dictionary<string, JsonNode?> written = [];

    public string? Message { get; private set; }

    public IReadOnlyDictionary<string, JsonNode?> Read => read;

    public IReadOnlyDictionary<string, JsonNode?> Written => written;


    public string ShownInput(string pin) => FlowValues.Shown(read.GetValueOrDefault(pin));


    public string ShownOutput(string pin) => FlowValues.Shown(written.GetValueOrDefault(pin));


    public string ReadText(string pin) => FlowValues.Text(read.GetValueOrDefault(pin));


    public async Task<JsonNode?> Value(string pin)
    {
        var value = await run.ValueOf(node, FlowNodeType.Find(node.Type)!.InputOf(pin)!);
        read[pin] = value?.DeepClone();
        return value;
    }


    public async Task<string> Text(string pin) => FlowValues.Text(await Value(pin));


    public async Task<bool> Boolean(string pin) => FlowValues.Boolean(await Value(pin));


    public bool IsConnected(string pin) => run.IsConnected(node, pin);


    public void Output(string pin, JsonNode? value)
    {
        run.SetOutput(node, pin, value);
        written[pin] = value?.DeepClone();
    }


    public void Note(string message) => Message = message;
}
