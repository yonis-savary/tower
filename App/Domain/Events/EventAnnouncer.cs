using App.Channels;
using App.Helpers;
using App.Models;

namespace App.Domain.Events;

public sealed class EventAnnouncer(DevicesChannel devices)
{
    // Only its own configuration receives the event of a beacon, unless the beacon emits to the workspace
    public async Task Announce(long workspace, long history, string @event, string payload, long? beacon = null)
    {
        await devices.SendEvent(workspace, history, @event, payload, beacon);

        // TODO(ROADMAP step 10): enqueue the push notifications and the live handlers, skipped for a beacon that does not emit to the workspace
    }

    public Task Announce(History line, IReadOnlyDictionary<string, object?> payload) =>
        Announce(line.Workspace, line.Id, line.Type, JsonPayload.Of(payload));
}
