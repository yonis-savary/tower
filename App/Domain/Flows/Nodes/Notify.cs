namespace App.Domain.Flows.Nodes;

// A push notification to the browsers of the author of the flow
public sealed class Notify : FlowAction
{
    public override string Type => "action.notify";

    protected override IReadOnlyList<FlowPin> DataInputs =>
    [
        FlowPin.Text("title", "{workspace} · {event}"), FlowPin.Text("message"), FlowPin.Text("url")
    ];


    public override async Task<string?> Execute(FlowStep step)
    {
        var (title, body, given) =
            (await step.Text("title"), await step.Text("message"), (await step.Text("url")).Trim());
        if (given != "" && !IsOpenable(given))
            throw new FlowNodeFailure(
                $"url must be an http(s) address or a path of Tower starting with /, got {given}");

        var run = step.Run;
        var url = given != "" ? given :
            run.Line is { } line ? $"/history?workspace={run.Workspace.Id}&line={line.Id}" : "/automation?tab=flows";
        if (run.Manual)
        {
            step.Note($"would notify \"{title}\": {body} ({url})");
            return Then;
        }

        await run.Push.NotifyMember(
            run.Workspace,
            run.Flow.User,
            title,
            body,
            $"flow-{run.Flow.Id}-{step.Node.Id}",
            url);

        step.Note($"notified \"{title}\"");
        return Then;
    }


    // The browser opens it on a click: a javascript: or data: address from a payload would run in the page
    static bool IsOpenable(string url) =>
        url.StartsWith('/') && !url.StartsWith("//")
        || Uri.TryCreate(url, UriKind.Absolute, out var absolute) && absolute.Scheme is "http" or "https";
}
