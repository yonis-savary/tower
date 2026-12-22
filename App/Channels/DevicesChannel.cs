using System.Collections.Concurrent;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using App.Domain.AccessKeys;
using App.Domain.Events;
using App.Domain.Histories;
using App.Models;
using App.Requests.Events;
using Cube.Data;
using Cube.Helpers;
using Cube.Web.Http;
using Cube.Web.Http.Rules;
using Cube.Web.Websockets;
using Cube.Web.Websockets.Relays;

namespace App.Channels;

public sealed class DevicesChannel(AccessKeyService keys, HistoryService history) : Channel
{
    public const string HeaderClientId = "X-Tower-Client-Id";
    public const string HeaderSecret = "X-Tower-Secret";
    public const string HeaderHostname = "X-Tower-Hostname";
    public const string HeaderDeviceType = "X-Tower-Device-Type";
    public const int MaxHeaderLength = 150;

    public static readonly IReadOnlyList<string> DeviceTypes = ["desktop", "laptop", "mobile"];

    sealed record Connection(long AccessKey, string SecretHash);

    readonly ConcurrentDictionary<Guid, Connection> connections = new();

    // Why Tower is closing a connection
    readonly ConcurrentDictionary<Guid, string> closeReasons = new();

    public override string Route => "/devices";


    public override async Task<string?> Authorize(IReadOnlyDictionary<string, string> slugs, Request request) =>
        await Authenticate(request) is null ? "Invalid credentials" : null;


    public override async Task OnSubscribe(ChannelSubscriber subscriber)
    {
        var key = await Authenticate(subscriber.Request)
                  ?? throw new InvalidOperationException(
                      "The access key of an accepted device no longer authenticates");

        connections[subscriber.Id] = new Connection(key.Id, key.SecretHash);
        await keys.MarkUsed(key);

        var uuid = Guid.NewGuid().ToString();
        var workspace = (await Workspace.FindAsync(key.Workspace))!;
        await subscriber.Send(
            new
            {
                type = "connection",
                uuid,
                workspace = workspace.Id,
                workspace_name = workspace.Name,
            });

        var device = Describe(subscriber.Request, key.Name, uuid);
        await ConnectedDevices.Instance.Add(subscriber.Id, key.Workspace, device);
        await history.Log(key.Workspace, "device.connected", device.ToDetails(), HistoryService.OriginDevice);
    }


    public override async Task OnUnsubscribe(ChannelSubscriber subscriber)
    {
        var reason = closeReasons.TryRemove(subscriber.Id, out var closedFor) ? closedFor : "connection_closed";
        connections.TryRemove(subscriber.Id, out _);

        if (await ConnectedDevices.Instance.Remove(subscriber.Id) is not { } removed)
            return;

        await history.Log(
            removed.Workspace,
            "device.disconnected",
            new Dictionary<string, object?>
            {
                ["uuid"] = removed.Device.Uuid,
                ["hostname"] = removed.Device.Hostname,
                ["access_key"] = removed.Device.AccessKey,
                ["reason"] = reason,
            },
            HistoryService.OriginDevice);
    }


    public ConnectedDevice Describe(Request request, string accessKey, string uuid)
    {
        var type = request.GetHeader(HeaderDeviceType);

        return new ConnectedDevice(
            uuid,
            CleanHeader(request.GetHeader(HeaderHostname)),
            type is not null && DeviceTypes.Contains(type) ? type : "unknown",
            CleanHeader(request.GetHeader("User-Agent")),
            accessKey,
            DateTimeConfiguration.Resolve()
                .Now()
                .ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture));
    }


    // Written by the client, shown in the browsers: no control character, no unbounded length
    static string? CleanHeader(string? value)
    {
        var printable = (value ?? "")
            .EnumerateRunes()
            .Where(rune => Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned))
            .Take(MaxHeaderLength);
        var clean = string.Concat(printable.Select(rune => rune.ToString())).Trim();

        return clean == "" ? null : clean;
    }


    public Task SendEvent(long workspace, long id, string @event, string payload) =>
        Emit(
            new
            {
                type = "event",
                workspace,
                id,
                @event,
                payload,
            });


    public Task DisconnectDevice(long workspace, string uuid, string reason) =>
        Emit(
            new
            {
                type = "disconnect",
                workspace,
                uuid,
                reason,
            });


    public Task DisconnectKey(long accessKey, string reason) =>
        Emit(
            new
            {
                type = "disconnect",
                access_key = accessKey,
                reason,
            });


    public override Task<bool> Deliver(ChannelSubscriber subscriber, WebsocketSignal signal)
    {
        var data = (IReadOnlyDictionary<string, object?>)JsonHelpers.Parse(signal.Payload)!;

        return data.GetValueOrDefault("type") switch
        {
            "event" => DeliverEvent(subscriber, data),
            "disconnect" => Disconnect(subscriber, data),
            _ => base.Deliver(subscriber, signal),
        };
    }


    // The listened patterns are read at each event: a change made in the front applies without reconnecting
    async Task<bool> DeliverEvent(ChannelSubscriber subscriber, IReadOnlyDictionary<string, object?> data)
    {
        var workspace = Convert.ToInt64(data["workspace"]);
        var connected = ConnectedDevices.Instance;
        if (!connections.TryGetValue(subscriber.Id, out var connection)
            || !connected.ConnectionsIn(workspace).Contains(subscriber.Id))
            return false;

        var key = await AccessKey.FindAsync(connection.AccessKey);
        if (key is null || !await IsStillValid(key, connection))
            return false;

        var @event = (string)data["event"]!;
        if (!keys.Listens(key.ListenPatterns, @event))
            return false;

        var id = Convert.ToInt64(data["id"]);
        var payload = (string)data["payload"]!;
        var device = connected.DeviceOf(subscriber.Id);
        var delivery = await history.LogDelivery(id, device.Uuid, device.Hostname, payload, key.Id);

        await subscriber.Send(
            new
            {
                type = "event",
                id,
                delivery = delivery.Id,
                workspace,
                @event,
                payload = JsonHelpers.Parse(payload),
            });
        return true;
    }


    async Task<bool> Disconnect(ChannelSubscriber subscriber, IReadOnlyDictionary<string, object?> data)
    {
        if (!connections.TryGetValue(subscriber.Id, out var connection))
            return false;

        var isTarget = data.GetValueOrDefault("uuid") is string uuid
            ? ConnectedDevices.Instance.ConnectionsOf(Convert.ToInt64(data["workspace"]), uuid).Contains(subscriber.Id)
            : connection.AccessKey == Convert.ToInt64(data["access_key"]);
        if (!isTarget)
            return false;

        var reason = (string)data["reason"]!;
        closeReasons[subscriber.Id] = reason;
        await subscriber.Send(
            new
            {
                type = "disconnect",
                reason,
            });
        await subscriber.Close(WebSocketCloseStatus.NormalClosure, reason);
        return true;
    }


    public override Rule? GetMessageRule() =>
        Param.Object(
            new()
            {
                ["type"] = Param.String().InArray(["response"]),
                ["delivery"] = Param.Integer(),
                ["status"] = Param.String().InArray(HistoryService.DeliveryAnswers),
                ["exit_code"] = Param.Integer(nullable: true).Optional(),
                ["output"] = Param.String(trim: false, nullable: true).Optional(),
                ["next"] = Param.Array(
                        Param.Object(
                            new()
                            {
                                ["type"] = TriggerEventRequest.TypeRule(),
                                ["payload"] = TriggerEventRequest.ObjectPayloadRule().Optional(),
                            }))
                    .WithValueCondition(
                        next => ((IEnumerable<object?>)next!).Count() <= EventService.MaxNextEvents,
                        $"{{key}} lists {EventService.MaxNextEvents} events at most")
                    .Optional(),
            });


    // What a connector answers for a delivery: `running` when its handler starts, then the result
    public override async Task OnMessage(ChannelSubscriber from, object? data)
    {
        var message = (IReadOnlyDictionary<string, object?>)data!;
        if (!connections.TryGetValue(from.Id, out var connection))
            return;

        var key = await AccessKey.FindAsync(connection.AccessKey);
        if (key is null || !await IsStillValid(key, connection))
            return;

        var recorded = await history.RecordResponse(
            key.Id,
            Convert.ToInt64(message["delivery"]),
            (string)message["status"]!,
            message.GetValueOrDefault("exit_code") is { } exitCode ? Convert.ToInt64(exitCode) : null,
            message.GetValueOrDefault("output") as string);
        if (!recorded || message.GetValueOrDefault("next") is not IEnumerable<object?> next || !next.Any())
            return;

        // Resolved here: the service announces through this channel
        await Inject<EventService>()
            .TriggerNext(Convert.ToInt64(message["delivery"]), next.Cast<IReadOnlyDictionary<string, object?>>());
    }


    // Revoking or rotating a key closes its connections through an emit, which may not arrive, and disabling its creator through nothing
    async Task<bool> IsStillValid(AccessKey key, Connection connection) =>
        key.RevokedAt is null && key.SecretHash == connection.SecretHash && await keys.CreatorAllows(key);


    Task<AccessKey?> Authenticate(Request request) =>
        keys.Authenticate(request.GetHeader(HeaderClientId) ?? "", request.GetHeader(HeaderSecret) ?? "");
}
