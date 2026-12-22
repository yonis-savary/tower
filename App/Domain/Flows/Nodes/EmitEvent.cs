using System.Text.Json.Nodes;
using App.Helpers;
using App.Requests.Events;

namespace App.Domain.Flows.Nodes;

public sealed class EmitEvent : FlowAction
{
    public override string Type => "action.emit";

    protected override IReadOnlyList<FlowPin> DataInputs =>
        [FlowPin.Text("type"), FlowPin.Json("payload", new JsonObject())];


    public override async Task<string?> Execute(FlowStep step)
    {
        var type = await step.Text("type");
        if (!TriggerEventRequest.IsType(type))
            throw new FlowNodeFailure($"type must be an event type, lowercase words separated by dots, got \"{type}\"");

        var payload = await step.Value("payload") is JsonObject values ? JsonPayload.Of(values) : null;
        if (payload is null || !TriggerEventRequest.IsPayload(payload))
            throw new FlowNodeFailure(
                $"payload must be a JSON object of {TriggerEventRequest.MaxPayloadBytes} bytes at most");

        if (step.Run.Manual)
        {
            step.Note($"would emit {type} {payload}");
            return Then;
        }

        if (await step.Run.Events.TriggerFromFlow(step.Run.Flow, step.Run.Line, type, payload) is { } refusal)
            throw new FlowNodeFailure(refusal);

        step.Note($"emitted {type}");
        return Then;
    }
}
