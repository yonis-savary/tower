using App.Channels;
using App.Domain.AccessKeys;
using App.Domain.Events;
using App.Domain.Histories;
using App.Domain.Webhooks;
using App.Models;
using Cube.Data;

namespace App.Domain.Beacons;

public sealed record BeaconWebhookDefinition(string Name, IReadOnlyList<string> Events);

public sealed record CreatedBeaconWebhook(Webhook Webhook, string Secret);

public sealed record CreatedBeacon(Beacon Beacon, IReadOnlyList<CreatedBeaconWebhook> Webhooks, AccessKey Key, string KeySecret);

public sealed class BeaconService(HistoryService history, WebhookService webhooks, AccessKeyService keys, DevicesChannel devices)
{
    public const int MinHours = 1;
    public const int MaxHours = 168;
    public const int MaxActive = 5;
    public const int MaxWebhooks = 5;

    // Newest first, with their webhooks
    public Task<Bunch<Beacon>> ListFor(long workspace) =>
        Beacon.Select(["webhooks"])
            .Where("workspace", workspace)
            .Order("id", "DESC")
            .ToBunchAsync();

    public async Task<Beacon?> Find(long workspace, long id) =>
        await Beacon.FindAsync(id) is { } beacon && beacon.Workspace == workspace ? beacon : null;

    // Its webhooks and its configuration only serve the beacon: the configuration receives its events alone, whatever
    // it listens to, unless `receiveWorkspace` opens it. Null when the workspace already has as many active beacons
    // as it may
    public async Task<CreatedBeacon?> Create(
        long workspace,
        long user,
        string name,
        int hours,
        IReadOnlyList<BeaconWebhookDefinition> webhookDefinitions,
        IReadOnlyList<string>? receiveWorkspace = null,
        bool emitToWorkspace = false)
    {
        if (await ActiveIn(workspace) >= MaxActive)
            return null;

        var expiresAt = DateTime.UtcNow.AddHours(hours);
        List<string>? received = receiveWorkspace is null ? null : [.. receiveWorkspace.Distinct()];
        var details = new Dictionary<string, object?>
        {
            ["name"] = name,
            ["expires_at"] = DateTimeConfiguration.Resolve().Format(expiresAt),
        };
        if (received is not null)
            details["receive_workspace"] = received;
        if (emitToWorkspace)
            details["emit_to_workspace"] = true;

        var line = await history.Log(workspace, "beacon.created", details, user: user);
        var beacon = await new Beacon
        {
            Workspace = workspace,
            Name = name,
            History = line.Id,
            CreatedBy = user,
            ExpiresAt = expiresAt,
            ReceiveWorkspace = received,
            EmitToWorkspace = emitToWorkspace,
            CreatedAt = DateTime.UtcNow,
        }.SaveAsync();

        var created = new List<CreatedBeaconWebhook>();
        foreach (var definition in webhookDefinitions)
        {
            var (webhook, secret) = await webhooks.Create(workspace, definition.Name, definition.Events, beacon: beacon.Id);
            created.Add(new CreatedBeaconWebhook(webhook, secret!));
        }
        var (key, keySecret) = await keys.Create(workspace, user, $"Beacon {name}", beacon: beacon.Id);

        return new CreatedBeacon((await Beacon.FindAsync(beacon.Id))!, created, key, keySecret);
    }

    // Revokes its configuration, which disconnects its devices; its webhooks refuse the calls from now on. `user` is
    // who expired it before its time, null when it reached it. False when it is already expired
    public async Task<bool> Expire(Beacon beacon, long? user = null)
    {
        if (beacon.ExpiredAt is not null)
            return false;

        beacon.ExpiredAt = DateTime.UtcNow;
        await beacon.SaveAsync();

        var beaconKeys = await AccessKey.Select()
            .Where("beacon", beacon.Id)
            .Where("revoked_at", null)
            .FetchAsync();
        foreach (var key in beaconKeys)
        {
            await keys.Revoke(key);
            await devices.DisconnectKey(key.Id, "revoked");
        }

        await history.Log(
            beacon.Workspace,
            "beacon.expired",
            new Dictionary<string, object?> { ["name"] = beacon.Name, ["manual"] = user is not null },
            user: user,
            parent: beacon.History);

        return true;
    }

    public async Task ExpireDue()
    {
        var due = await Beacon.Select()
            .Where("expired_at", null)
            .Where("expires_at", DateTime.UtcNow, "<=")
            .FetchAsync();

        foreach (var beacon in due)
            await Expire(beacon);
    }

    public long CountEvents(Beacon beacon) => history.CountChildren(beacon.History, EventService.HistoryType);

    // Deletes the beacons created before the retention of the history, with their lines, webhooks and configuration:
    // a beacon lasts a week at most, they are expired long before
    public async Task PurgeExpired(HistoryConfiguration configuration)
    {
        var expired = await Beacon.Select()
            .Where("created_at", DateTime.UtcNow.AddDays(-configuration.RetentionDays), "<")
            .FetchAsync();

        foreach (var beacon in expired)
            await Delete(beacon);
    }

    static async Task Delete(Beacon beacon)
    {
        var beaconKeys = await AccessKey.Select().Where("beacon", beacon.Id).FetchAsync();
        var beaconWebhooks = await Webhook.Select().Where("beacon", beacon.Id).FetchAsync();
        var lines = await History.Select().Where("parent", beacon.History).FetchAsync();

        List<object?> keyIds = [.. beaconKeys.Select(key => (object?)key.Id)];
        List<object?> webhookIds = [.. beaconWebhooks.Select(webhook => (object?)webhook.Id)];
        List<object?> lineIds = [.. lines.Select(line => (object?)line.Id)];

        if (keyIds.Count > 0)
        {
            await EventDelivery.Delete().WhereIn("access_key", keyIds).ExecuteAsync();
            await ConfigDownload.Delete().WhereIn("access_key", keyIds).ExecuteAsync();
        }
        if (lineIds.Count > 0)
        {
            await EventDelivery.Delete().WhereIn("history", lineIds).ExecuteAsync();
            await History.Delete().WhereIn("id", lineIds).ExecuteAsync();
        }
        await EventDelivery.Delete().Where("history", beacon.History).ExecuteAsync();
        await History.DeleteIdAsync(beacon.History);
        if (webhookIds.Count > 0)
            await WebhookCall.Delete().WhereIn("webhook", webhookIds).ExecuteAsync();
        await Webhook.Delete().Where("beacon", beacon.Id).ExecuteAsync();
        await AccessKey.Delete().Where("beacon", beacon.Id).ExecuteAsync();
        await Beacon.DeleteIdAsync(beacon.Id);
    }

    async Task<long> ActiveIn(long workspace) =>
        await Beacon.Select()
            .Where("workspace", workspace)
            .Where("expired_at", null)
            .Where("expires_at", DateTime.UtcNow, ">")
            .CountAsync();
}
