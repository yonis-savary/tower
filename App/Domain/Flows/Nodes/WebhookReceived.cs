namespace App.Domain.Flows.Nodes;

// Starts the flow when its URL, /api/flow-hooks/{key}, is called: `key` is written by Tower when the flow is saved. With
// a secret, the call must also give it, or sign its body with it, as a call to a secured webhook does
public sealed class WebhookReceived : FlowTrigger
{
    public const string TypeName = "webhook.received";

    public override string Type => TypeName;

    public override FlowSignalKind SignalKind => FlowSignalKind.Webhook;

    public override IReadOnlyList<FlowPin> Inputs => [FlowPin.Setting("key"), FlowPin.Secret()];

    public override IReadOnlyList<FlowPin> Outputs => [FlowPin.Exec(FlowAction.Then), FlowPin.Json("payload")];

    public override string Start(FlowStep step)
    {
        step.Output("payload", step.Run.Payload.DeepClone());
        return FlowAction.Then;
    }
}
