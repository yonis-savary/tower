using App.Domain.Flows;
using Cube.Queues;

namespace App.Queues;

public sealed class FlowQueue(FlowRunner runner) : JobQueue<QueuedFlowSignal>
{
    public override Task Handle(QueuedFlowSignal item) => runner.Deliver(item);
}
