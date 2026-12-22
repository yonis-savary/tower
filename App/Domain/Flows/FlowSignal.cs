using System.Text.Json.Nodes;
using App.Models;

namespace App.Domain.Flows;

public enum FlowSignalKind
{
    Event,
    Schedule,
    Webhook,
}

// `Name` is the type of an event; `Node` aims a schedule tick, a webhook call or a test run at one trigger
public sealed record FlowSignal(
    FlowSignalKind Kind,
    string Name,
    JsonObject Payload,
    History? Line = null,
    string? Node = null)
{
    public static FlowSignal ForEvent(string type, JsonObject payload, History? line = null) =>
        new(FlowSignalKind.Event, type, payload, line);


    public static FlowSignal ForNode(FlowSignalKind kind, string node, JsonObject payload) =>
        new(
            kind,
            kind.ToString().ToLowerInvariant(),
            payload,
            Node: node);
}

// As queued for the flows: `Flow` and `Node` set for a signal meant for one trigger, `History` for an event
public sealed record QueuedFlowSignal(
    long Workspace,
    FlowSignalKind Kind,
    string Name,
    string Payload,
    long? History = null,
    long? Flow = null,
    string? Node = null);
