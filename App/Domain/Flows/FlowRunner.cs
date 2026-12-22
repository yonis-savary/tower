using System.Diagnostics;
using System.Text.Json.Nodes;
using App.Domain.Events;
using App.Domain.Flows.Nodes;
using App.Domain.Notifications;
using App.Helpers;
using App.Infrastructure.Sandbox;
using App.Infrastructure.Security;
using App.Models;
using App.Queues;
using App.Requests.Rules;
using Cube.Data;

namespace App.Domain.Flows;

public sealed class FlowRunner(
    FlowService flows,
    FlowSecretService secrets,
    EventService events,
    PushService push,
    SandboxClient sandbox,
    ApiTokenService tokens,
    DateTimeConfiguration dates)
{
    public const string StatusSucceeded = "succeeded";
    public const string StatusFailed = "failed";


    // The flows are read again for each signal: a change applies at once
    public async Task Deliver(QueuedFlowSignal item)
    {
        if (await Workspace.FindAsync(item.Workspace) is not { } workspace)
            return;

        var payload = PayloadOf(item.Payload);
        if (item.Flow is { } flowId)
        {
            if (await flows.Find(workspace.Id, flowId) is { Enabled: true } flow)
                await Run(
                    flow,
                    workspace,
                    new FlowSignal(item.Kind, item.Name, payload, Node: item.Node),
                    manual: false);
            return;
        }

        var line = item.History is { } history ? await History.FindAsync(history) : null;
        foreach (var flow in await flows.ListeningFlows(workspace.Id, item.Name))
            await Run(flow, workspace, FlowSignal.ForEvent(item.Name, payload, line), manual: false);
    }


    // The queue is built here, it needs this runner
    public async Task QueueDueSchedules()
    {
        var queue = Inject<FlowQueue>();
        foreach (var signal in await DueSchedules(DateTime.UtcNow))
            await queue.PushAsync(signal);
    }


    public async Task<IReadOnlyList<QueuedFlowSignal>> DueSchedules(DateTime moment)
    {
        var minute = Instant.ToMinute(moment);
        var localMinute = dates.ToApplicationTime(minute).DateTime;
        var payload = JsonPayload.Of(new { at = dates.ToApplicationTime(minute) });

        var due = new List<QueuedFlowSignal>();
        foreach (var flow in await flows.EnabledFlows())
        {
            foreach (var node in FlowGraph.Parse(flow.Graph)
                         .Nodes.Where(node =>
                             FlowNodeType.Find(node.Type) is ScheduledTrigger schedule
                             && schedule.IsDue(node, localMinute)))
                due.Add(
                    new QueuedFlowSignal(
                        flow.Workspace,
                        FlowSignalKind.Schedule,
                        "schedule",
                        payload,
                        Flow: flow.Id,
                        Node: node.Id));
        }

        return due;
    }


    // Saved, paused or not: a test run aimed at `node` starts from that trigger alone, else from the event triggers
    // listening to `event`
    public Task<FlowRun> RunManually(Flow flow, Workspace workspace, string @event, string payload, string? node)
    {
        var kind = node is not null && FlowGraph.Parse(flow.Graph).NodeOf(node) is { } start
                                    && FlowNodeType.Find(start.Type) is FlowTrigger trigger
            ? trigger.SignalKind
            : FlowSignalKind.Event;
        var signal = kind == FlowSignalKind.Event
            ? new FlowSignal(kind, @event, PayloadOf(payload), Node: node)
            : FlowSignal.ForNode(kind, node!, PayloadOf(payload));

        return Run(flow, workspace, signal, manual: true);
    }


    // Every trigger of the graph answering the signal starts the run once, in the order of the graph
    async Task<FlowRun> Run(Flow flow, Workspace workspace, FlowSignal signal, bool manual)
    {
        var clock = Stopwatch.StartNew();
        var graph = FlowGraph.Parse(flow.Graph);
        var names = graph.Nodes.Select(node => FlowNodeType.Find(node.Type)!.SecretNameOf(node))
            .OfType<string>()
            .ToHashSet();
        var execution = new FlowExecution(
            flow,
            workspace,
            signal,
            manual,
            graph,
            events,
            push,
            sandbox,
            tokens,
            await secrets.ValuesFor(flow, names));

        var succeeded = true;
        foreach (var node in graph.Nodes)
        {
            if (FlowNodeType.Find(node.Type) is FlowTrigger trigger && trigger.Answers(node, signal))
                succeeded &= await execution.Run(node, trigger);
        }

        var run = new FlowRun
        {
            Flow = flow.Id,
            History = signal.Line?.Id,
            Event = signal.Name,
            Manual = manual,
            Status = succeeded ? StatusSucceeded : StatusFailed,
            Steps = JsonPayload.Of(
                execution.Steps.Select(step => new
                {
                    node = step.Node,
                    type = step.Type,
                    next = step.Next,
                    message = step.Message,
                    error = step.Error,
                    duration_ms = step.DurationMs,
                    debug = step.Debug,
                })),
            DurationMs = clock.ElapsedMilliseconds,
            CreatedAt = DateTime.UtcNow,
        };
        await flows.Record(run);

        return run;
    }


    static JsonObject PayloadOf(string payload) => JsonNode.Parse(payload) as JsonObject ?? [];
}
