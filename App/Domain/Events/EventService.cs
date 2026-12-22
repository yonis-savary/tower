using System.Text.Json;
using App.Domain.AccessKeys.Connector;
using App.Domain.Events.Types;
using App.Domain.Histories;
using App.Helpers;
using App.Models;
using App.Requests.Events;
using Cube.Data;
using Cube.Env.Logging;
using Microsoft.Extensions.Logging;

namespace App.Domain.Events;

public sealed class EventService(EventAnnouncer announcer, HistoryService history, ConnectorConfiguration connector)
{
    public const string HistoryType = "event.triggered";

    public const int MaxNextEvents = 10;

    // Flows answering each other's events: past this length, they emit nothing
    public const int MaxFlowChain = 5;


    public async Task<History> TriggerAsUser(long workspace, long user, string type, string payload)
    {
        var line = await history.Log(workspace, HistoryType, Details(type, payload), user: user, signal: Signal(type));
        await announcer.Announce(workspace, line.Id, type, payload);

        return line;
    }


    // The event types already used in a workspace, to suggest while typing one: each type once per source, sorted
    public async Task<IReadOnlyList<object>> SuggestedTypes(long workspace)
    {
        var suggestions = new List<object>();
        foreach (var source in Bunch.FromImplements<IEventTypeSource>())
        {
            var types = (await source.TypesOf(workspace)).Distinct()
                .Order(StringComparer.Ordinal)
                .ToList();
            if (types.Count == 0)
                continue;

            suggestions.Add(
                new
                {
                    source = source.Name,
                    types,
                });
        }

        return suggestions;
    }


    // The events a connector described in its final answer: it only sends those of the handlers that succeeded.
    // A chain never goes on to the type of the event it answers
    public async Task TriggerNext(long delivery, IEnumerable<IReadOnlyDictionary<string, object?>> next)
    {
        if (!connector.AllowNextEvents)
            return;
        if (await EventDelivery.FindAsync(delivery) is not
            { Status: HistoryService.DeliverySucceeded or HistoryService.DeliveryFailed } found)
            return;
        if (await History.FindAsync(found.History) is not { } answered)
            return;

        var answeredType = EventTypeOf(answered);
        foreach (var @event in next)
        {
            var type = (string)@event["type"]!;
            if (type == answeredType)
            {
                Logger.Instance.LogWarning(
                    "A connector answered {Type} with the same event as next, ignored (delivery {Delivery})",
                    answeredType,
                    delivery);
                continue;
            }

            await TriggerFromDevice(
                answered,
                found,
                type,
                JsonPayload.Of(@event.GetValueOrDefault("payload") ?? new Dictionary<string, object?>()));
        }
    }


    // The events a flow emits while answering a line, or alone when nothing started it. A refusal when it answers the
    // type of that line, or past a chain of MaxFlowChain flows; null once sent
    public async Task<string?> TriggerFromFlow(Flow flow, History? answered, string type, string payload)
    {
        if (answered is not null && type == EventTypeOf(answered))
            return $"a flow may not answer {type} with an event of the same type";
        if (answered is not null
            && await ChainLength(answered, HistoryService.OriginFlow, MaxFlowChain) >= MaxFlowChain)
            return $"{MaxFlowChain} flows answered one another up to this event: the chain stops here";

        var details = Details(
            type,
            payload,
            new Dictionary<string, object?>
            {
                ["flow"] = flow.Private ? null : flow.Name,
                ["answering"] = answered?.Id,
            });
        var line = await history.Log(
            flow.Workspace,
            HistoryType,
            details,
            HistoryService.OriginFlow,
            signal: Signal(type, new Dictionary<string, object?> { ["source"] = flow.Id }));
        await announcer.Announce(flow.Workspace, line.Id, type, payload);

        return null;
    }


    static async Task<int> ChainLength(History? line, string origin, int max)
    {
        var length = 0;
        while (line is not null && line.Origin == origin && length < max)
        {
            length++;
            var details = JsonPayload.Parse(line.Details);
            line = details.ValueKind == JsonValueKind.Object && details.TryGetProperty("answering", out var answering)
                                                             && answering.TryGetInt64(out var id)
                ? await History.FindAsync(id)
                : null;
        }

        return length;
    }


    // The type the devices received for a line: the event itself for an `event.triggered` line
    public static string EventTypeOf(History line)
    {
        if (line.Type != HistoryType)
            return line.Type;

        var details = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(line.Details);
        return details is not null && details.TryGetValue("event", out var type)
                                   && type.ValueKind == JsonValueKind.String
            ? type.GetString()!
            : line.Type;
    }


    // Oldest first
    public Task<Bunch<QuickAction>> ListQuickActions(long workspace) =>
        QuickAction.Select()
            .Where("workspace", workspace)
            .Order("id", "ASC")
            .ToBunchAsync();


    public Task<QuickAction> CreateQuickAction(
        long workspace,
        string name,
        string? description,
        string type,
        string payload) =>
        new QuickAction
        {
            Workspace = workspace,
            Name = name,
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            Type = type,
            Payload = payload,
            CreatedAt = DateTime.UtcNow,
        }.SaveAsync();


    // `values` are by parameter name of its payload; null once the event is launched
    public async Task<PayloadRefusal?> TriggerQuickAction(
        long workspace,
        long user,
        QuickAction action,
        IReadOnlyDictionary<string, object?> values)
    {
        var (payload, refusal) = PayloadTemplate.Render(action.Payload, values, TriggerEventRequest.MaxPayloadBytes);
        if (refusal is not null)
            return refusal;

        await TriggerAsUser(workspace, user, action.Type, payload!);
        return null;
    }


    public Task DeleteQuickAction(QuickAction action) => QuickAction.DeleteIdAsync(action.Id);


    public async Task<QuickAction?> FindQuickAction(long workspace, long id) =>
        await QuickAction.FindAsync(id) is { } action && action.Workspace == workspace ? action : null;


    async Task TriggerFromDevice(History answered, EventDelivery delivery, string type, string payload)
    {
        var details = Details(
            type,
            payload,
            new Dictionary<string, object?>
            {
                ["device"] = delivery.Hostname,
                ["answering"] = answered.Id,
            });
        var signal = Signal(type, new Dictionary<string, object?> { ["device"] = delivery.ConnectionUuid });
        var line = await history.Log(
            answered.Workspace,
            HistoryType,
            details,
            HistoryService.OriginDevice,
            signal: signal);

        await announcer.Announce(answered.Workspace, line.Id, type, payload);
    }


    static Dictionary<string, object?> Details(
        string type,
        string payload,
        IReadOnlyDictionary<string, object?>? extra = null) =>
        Merged(
            new Dictionary<string, object?>
            {
                ["event"] = type,
                ["payload"] = JsonPayload.Parse(payload),
            },
            extra);


    static Dictionary<string, object?> Signal(string type, IReadOnlyDictionary<string, object?>? extra = null) =>
        Merged(new Dictionary<string, object?> { ["event"] = type }, extra);


    static Dictionary<string, object?> Merged(
        Dictionary<string, object?> values,
        IReadOnlyDictionary<string, object?>? extra)
    {
        foreach (var (key, value) in extra ?? new Dictionary<string, object?>())
            values[key] = value;

        return values;
    }
}
