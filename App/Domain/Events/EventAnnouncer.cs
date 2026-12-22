using App.Channels;
using App.Domain.Flows;
using App.Helpers;
using App.Models;
using App.Queues;

namespace App.Domain.Events;

public sealed class EventAnnouncer(DevicesChannel devices, FlowService flows)
{
    public async Task Announce(long workspace, long history, string @event, string payload)
    {
        await devices.SendEvent(workspace, history, @event, payload);

        // Queued: a slow flow delays neither the request nor the loop that produced the event. The queue is built here,
        // the flow runner needing the event service, which needs this announcer
        if (await flows.MayRun(workspace, @event))
            await Inject<FlowQueue>()
                .PushAsync(new QueuedFlowSignal(workspace, FlowSignalKind.Event, @event, payload, history));
    }


    public Task Announce(History line, IReadOnlyDictionary<string, object?> payload) =>
        Announce(line.Workspace, line.Id, line.Type, JsonPayload.Of(payload));
}
