using System.Text;
using App.Helpers;

namespace App.Domain.Flows.Nodes;

// Starts the flow when its URL, /api/flow-hooks/{key}, is called: `key` is written by Tower when the flow is saved. With
// a secret, the call must also give it, or sign its body with it, as a call to a secured webhook does
public sealed class WebhookReceived : FlowTrigger
{
    public const string TypeName = "webhook.received";

    // Well above the events of Tower: a forge sends a whole pull request or push, often over 16 KiB
    public const int MaxPayloadBytes = 1024 * 1024;


    public static bool IsPayload(string payload) =>
        Encoding.UTF8.GetByteCount(payload) <= MaxPayloadBytes && JsonPayload.IsObject(payload);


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
