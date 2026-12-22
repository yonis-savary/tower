using System.Text.Json.Nodes;
using App.Domain.Events;

namespace App.Domain.Flows.Nodes;

// Without a wired `source`, reads the payload of the event that started the run. A missing path reads the wired
// `fallback`, and fails the run without one: a null field is a value
public sealed class PayloadField : FlowFunction
{
    public override string Type => "value.field";

    public override IReadOnlyList<FlowPin> Inputs =>
        [FlowPin.Json("source"), FlowPin.Setting("path"), FlowPin.Wired("fallback")];

    public override IReadOnlyList<FlowPin> Outputs => [FlowPin.Json("value")];


    public override async Task Evaluate(FlowStep step)
    {
        var source = step.IsConnected("source") ? await step.Value("source") : step.Run.Payload;
        var path = await step.Text("path");
        var found = path == ""
            ? FlowValues.Element(source)
            : EventPlaceholders.ElementAt(FlowValues.Element(source), path);

        if (found is { } element)
        {
            step.Output("value", JsonNode.Parse(element.GetRawText()));
            return;
        }

        if (!step.IsConnected("fallback"))
            throw new FlowNodeFailure($"the field \"{path}\" is missing and no default value is wired");

        step.Output("value", await step.Value("fallback"));
    }
}
