using App.Domain.Events;
using App.Domain.LiveHandlers;
using App.Sandbox;
using Cube.Queues;

namespace App.Queues;

// Runs the live handlers of each event out of what produced it. A busy sandbox puts the event back for a second, up
// to BusyAttempts times: the last attempt records the runs as unavailable
public sealed class LiveHandlerQueue(LiveHandlerRunner runner) : JobQueue<QueuedEvent>
{
    public const int BusyAttempts = 30;

    public override async Task Handle(QueuedEvent item)
    {
        try
        {
            await runner.Deliver(item, giveUpWhenBusy: Attempt >= BusyAttempts);
        }
        catch (SandboxBusy)
        {
            throw new RetryLater(TimeSpan.FromSeconds(1));
        }
    }
}
