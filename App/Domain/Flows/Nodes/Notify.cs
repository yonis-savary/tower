namespace App.Domain.Flows.Nodes;

// A push notification to the browsers of the author of the flow
public sealed class Notify : FlowAction
{
    public override string Type => "action.notify";

    protected override IReadOnlyList<FlowPin> DataInputs => [FlowPin.Text("title", "{workspace} · {event}"), FlowPin.Text("message")];

    public override async Task<string?> Execute(FlowStep step)
    {
        var (title, body) = (await step.Text("title"), await step.Text("message"));
        if (step.Run.Manual)
        {
            step.Note($"would notify \"{title}\": {body}");
            return Then;
        }

        var run = step.Run;
        var url = run.Line is { } line ? $"/history?workspace={run.Workspace.Id}&line={line.Id}" : "/automation?tab=flows";
        await run.Push.NotifyMember(run.Workspace, run.Flow.User, title, body, $"flow-{run.Flow.Id}-{step.Node.Id}", url);

        step.Note($"notified \"{title}\"");
        return Then;
    }
}
