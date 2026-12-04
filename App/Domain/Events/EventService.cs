using System.Text.Json;
using App.Domain.AccessKeys.Connector;
using App.Domain.Events.Types;
using App.Domain.Histories;
using App.Helpers;
using App.Models;
using App.Requests;
using Cube.Data;
using Cube.Env.Logging;
using Microsoft.Extensions.Logging;

namespace App.Domain.Events;

public sealed class EventService(EventAnnouncer announcer, HistoryService history, ConnectorConfiguration connector)
{
    public const string HistoryType = "event.triggered";

    public const int MaxNextEvents = 10;

    // Live handlers answering each other's events: past this length, their next events are dropped
    public const int MaxLiveHandlerChain = 5;

    public async Task<History> TriggerAsUser(long workspace, long user, string type, string payload)
    {
        var line = await history.Log(workspace, HistoryType, Details(type, payload), user: user, signal: Signal(type));
        await announcer.Announce(workspace, line.Id, type, payload);

        return line;
    }

    public async Task<History> TriggerFromWebhook(long workspace, long webhook, string webhookName, string type, string payload, Beacon? beacon = null)
    {
        var details = Details(type, payload, new Dictionary<string, object?> { ["webhook"] = webhookName });
        var signal = Signal(type, new Dictionary<string, object?> { ["source"] = webhook });
        var line = await history.Log(workspace, HistoryType, details, HistoryService.OriginWebhook, signal: signal, parent: beacon?.History);
        await announcer.Announce(workspace, line.Id, type, payload, beacon?.Id);

        return line;
    }

    public async Task<History> TriggerFromSchedule(long workspace, long schedule, string scheduleName, string type, string payload)
    {
        var details = Details(type, payload, new Dictionary<string, object?> { ["schedule"] = scheduleName });
        var line = await history.Log(workspace, HistoryType, details, HistoryService.OriginSchedule, signal: Signal(type, new Dictionary<string, object?> { ["source"] = schedule }));
        await announcer.Announce(workspace, line.Id, type, payload);

        return line;
    }

    // The event types already used in a workspace, to suggest while typing one: each type once per source, sorted
    public async Task<IReadOnlyList<object>> SuggestedTypes(long workspace)
    {
        var suggestions = new List<object>();
        foreach (var source in Bunch.FromImplements<IEventTypeSource>())
        {
            var types = (await source.TypesOf(workspace)).Distinct().Order(StringComparer.Ordinal).ToList();
            if (types.Count == 0)
                continue;

            suggestions.Add(new { source = source.Name, types });
        }

        return suggestions;
    }

    // The events a connector described in its final answer: it only sends those of the handlers that succeeded.
    // A chain never goes on to the type of the event it answers; the events answered for a beacon stay in it
    public async Task TriggerNext(long delivery, IEnumerable<IReadOnlyDictionary<string, object?>> next)
    {
        if (!connector.AllowNextEvents)
            return;
        if (await EventDelivery.FindAsync(delivery) is not { Status: HistoryService.DeliverySucceeded or HistoryService.DeliveryFailed } found)
            return;
        if (await History.FindAsync(found.History) is not { } answered)
            return;

        var beacon = await BeaconOf(found);
        if (beacon is { IsExpired: true })
            return;

        var answeredType = EventTypeOf(answered);
        foreach (var @event in next)
        {
            var type = (string)@event["type"]!;
            if (type == answeredType)
            {
                Logger.Instance.LogWarning("A connector answered {Type} with the same event as next, ignored (delivery {Delivery})", answeredType, delivery);
                continue;
            }

            await TriggerFromDevice(answered, found, type, JsonPayload.Of(@event.GetValueOrDefault("payload") ?? new Dictionary<string, object?>()), beacon);
        }
    }

    // The next events a live handler sent while answering a line. An invalid one, or one of the type it answers, is
    // dropped; so is everything past a chain of MaxLiveHandlerChain live handlers
    public async Task TriggerFromLiveHandler(LiveHandler handler, History answered, IReadOnlyList<JsonElement> next)
    {
        var answeredType = EventTypeOf(answered);
        if (next.Count > 0 && await LiveHandlerChainLength(answered) >= MaxLiveHandlerChain)
        {
            Logger.Instance.LogWarning("Live handler {Handler} answered a chain of {Max} live handlers, its next events are ignored", handler.Id, MaxLiveHandlerChain);
            return;
        }

        foreach (var @event in next.Take(MaxNextEvents))
        {
            var type = @event.ValueKind == JsonValueKind.Object && @event.TryGetProperty("type", out var typeValue) && typeValue.ValueKind == JsonValueKind.String ? typeValue.GetString()! : null;
            var payload = @event.ValueKind == JsonValueKind.Object && @event.TryGetProperty("payload", out var payloadValue) && payloadValue.ValueKind == JsonValueKind.Object
                ? JsonPayload.Of(payloadValue)
                : "{}";
            if (type is null || !TriggerEventRequest.IsType(type) || !TriggerEventRequest.IsPayload(payload) || type == answeredType)
            {
                Logger.Instance.LogWarning("Live handler {Handler} answered {Answered} with an invalid next event, or the same type, ignored", handler.Id, answeredType);
                continue;
            }

            var details = Details(type, payload, new Dictionary<string, object?> { ["handler"] = handler.Name, ["answering"] = answered.Id });
            var line = await history.Log(handler.Workspace, HistoryType, details, HistoryService.OriginLiveHandler, signal: Signal(type, new Dictionary<string, object?> { ["source"] = handler.Id }));
            await announcer.Announce(handler.Workspace, line.Id, type, payload);
        }
    }

    // The live handlers that answered one another up to this line
    static async Task<int> LiveHandlerChainLength(History? line)
    {
        var length = 0;
        while (line is { Origin: HistoryService.OriginLiveHandler } && length < MaxLiveHandlerChain)
        {
            length++;
            var details = JsonPayload.Parse(line.Details);
            line = details.ValueKind == JsonValueKind.Object && details.TryGetProperty("answering", out var answering) && answering.TryGetInt64(out var id)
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
        return details is not null && details.TryGetValue("event", out var type) && type.ValueKind == JsonValueKind.String ? type.GetString()! : line.Type;
    }

    // Oldest first
    public Task<Bunch<QuickAction>> ListQuickActions(long workspace) =>
        QuickAction.Select()
            .Where("workspace", workspace)
            .Order("id", "ASC")
            .ToBunchAsync();

    public Task<QuickAction> CreateQuickAction(long workspace, string name, string? description, string type, string payload) =>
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
    public async Task<PayloadRefusal?> TriggerQuickAction(long workspace, long user, QuickAction action, IReadOnlyDictionary<string, object?> values)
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

    async Task TriggerFromDevice(History answered, EventDelivery delivery, string type, string payload, Beacon? beacon)
    {
        var details = Details(type, payload, new Dictionary<string, object?> { ["device"] = delivery.Hostname, ["answering"] = answered.Id });
        var signal = Signal(type, new Dictionary<string, object?> { ["device"] = delivery.ConnectionUuid });
        var line = await history.Log(answered.Workspace, HistoryType, details, HistoryService.OriginDevice, signal: signal, parent: beacon?.History);

        await announcer.Announce(answered.Workspace, line.Id, type, payload, beacon?.Id);
    }

    static async Task<Beacon?> BeaconOf(EventDelivery delivery)
    {
        if (delivery.AccessKey is not { } keyId || await AccessKey.FindAsync(keyId) is not { Beacon: { } beacon })
            return null;

        return await Beacon.FindAsync(beacon);
    }

    static Dictionary<string, object?> Details(string type, string payload, IReadOnlyDictionary<string, object?>? extra = null) =>
        Merged(new Dictionary<string, object?> { ["event"] = type, ["payload"] = JsonPayload.Parse(payload) }, extra);

    static Dictionary<string, object?> Signal(string type, IReadOnlyDictionary<string, object?>? extra = null) =>
        Merged(new Dictionary<string, object?> { ["event"] = type }, extra);

    static Dictionary<string, object?> Merged(Dictionary<string, object?> values, IReadOnlyDictionary<string, object?>? extra)
    {
        foreach (var (key, value) in extra ?? new Dictionary<string, object?>())
            values[key] = value;

        return values;
    }
}
