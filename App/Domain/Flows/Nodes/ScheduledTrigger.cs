using System.Text.Json.Nodes;

namespace App.Domain.Flows.Nodes;

// A trigger the clock starts, checked every minute: no event is sent, the run alone is recorded
public abstract class ScheduledTrigger : FlowTrigger
{
    public override FlowSignalKind SignalKind => FlowSignalKind.Schedule;

    public override IReadOnlyList<FlowPin> Outputs => [FlowPin.Exec(FlowAction.Then), FlowPin.Text("at")];


    // `localMinute` is a minute of the application timezone
    public abstract bool IsDue(FlowNode node, DateTime localMinute);


    public sealed override string Start(FlowStep step)
    {
        step.Output("at", step.Run.Payload["at"]?.DeepClone());
        return FlowAction.Then;
    }


    protected JsonNode? SettingOf(FlowNode node, string pin) =>
        node.Inputs.GetValueOrDefault(pin) ?? InputOf(pin)!.Default;
}
