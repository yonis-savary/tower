using App.Domain.Events;
using App.Domain.Notifications;
using Cube.Queues;

namespace App.Queues;

// Sends the push notifications of each event out of the request, the scheduler tick or the websocket loop that
// produced it: a slow push service delays none of them
public sealed class PushQueue(PushService notifications) : JobQueue<QueuedEvent>
{
    public override Task Handle(QueuedEvent item) => notifications.Deliver(item);
}
