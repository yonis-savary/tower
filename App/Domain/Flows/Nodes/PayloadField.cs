using System.Text.Json.Nodes;
using App.Domain.Events;

namespace App.Domain.Flows.Nodes;

// Without a wired `source`, reads the payload of the event that started the run; `fallback` answers a path that is
// missing or null, and is only read then
public sealed class PayloadField : FlowFunction
{
    public override string Type => "value.field";

    public override IReadOnlyList<FlowPin> Inputs => [FlowPin.Json("source"), FlowPin.Setting("path"), FlowPin.Json("fallback")];

    public override IReadOnlyList<FlowPin> Outputs => [FlowPin.Json("value")];

    public override async Task Evaluate(FlowStep step)
    {
        var source = step.IsConnected("source") ? await step.Value("source") : step.Run.Payload;
        var path = await step.Text("path");
        var found = path == "" ? FlowValues.Element(source) : EventPlaceholders.ElementAt(FlowValues.Element(source), path);

        var value = found is { } element ? JsonNode.Parse(element.GetRawText()) : null;
        step.Output("value", value ?? await step.Value("fallback"));
    }
}
