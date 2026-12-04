using App.Channels;
using App.Domain.Notifications;
using App.Helpers;
using App.Models;
using App.Queues;

namespace App.Domain.Events;

public sealed class EventAnnouncer(DevicesChannel devices, PushService push)
{
    // Only its own configuration receives the event of a beacon, unless the beacon emits to the workspace: the push
    // notifications of the workspace too, then
    public async Task Announce(long workspace, long history, string @event, string payload, long? beacon = null)
    {
        await devices.SendEvent(workspace, history, @event, payload, beacon);

        if (beacon is not null && await Beacon.FindAsync(beacon.Value) is not { EmitToWorkspace: true })
            return;

        // TODO(ROADMAP step 10): the live handlers
        // Queued: a slow push service delays neither the request nor the loop that produced the event
        var queued = new QueuedEvent(workspace, history, @event, payload);
        if (await push.MayNotify(workspace))
            await Inject<PushQueue>().PushAsync(queued);
    }

    public Task Announce(History line, IReadOnlyDictionary<string, object?> payload) =>
        Announce(line.Workspace, line.Id, line.Type, JsonPayload.Of(payload));
}
