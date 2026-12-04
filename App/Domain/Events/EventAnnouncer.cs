using App.Channels;
using App.Domain.LiveHandlers;
using App.Domain.Notifications;
using App.Helpers;
using App.Models;
using App.Queues;

namespace App.Domain.Events;

public sealed class EventAnnouncer(DevicesChannel devices, PushService push, LiveHandlerService liveHandlers)
{
    // Only its own configuration receives the event of a beacon, unless the beacon emits to the workspace: the push
    // notifications and the live handlers of the workspace too, then
    public async Task Announce(long workspace, long history, string @event, string payload, long? beacon = null)
    {
        await devices.SendEvent(workspace, history, @event, payload, beacon);

        if (beacon is not null && await Beacon.FindAsync(beacon.Value) is not { EmitToWorkspace: true })
            return;

        // Queued: a slow push service or sandbox delays neither the request nor the loop that produced the event. The
        // queues are built here, the live handlers one needing the event service, which needs this announcer
        var queued = new QueuedEvent(workspace, history, @event, payload);
        if (await push.MayNotify(workspace))
            await Inject<PushQueue>().PushAsync(queued);
        if (await liveHandlers.MayRun(workspace, @event))
            await Inject<LiveHandlerQueue>().PushAsync(queued);
    }

    public Task Announce(History line, IReadOnlyDictionary<string, object?> payload) =>
        Announce(line.Workspace, line.Id, line.Type, JsonPayload.Of(payload));
}
