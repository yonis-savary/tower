using System.Text.Json;
using System.Text.Json.Nodes;
using App.Helpers;
using App.Sandbox;

namespace App.Domain.Flows.Nodes;

// A Python script run in the sandbox: it reads {event, payload, input, secret, workspace, flow} on its standard input,
// `result` is its standard output read as JSON, and what it sends with `tower.emit()` is emitted
public sealed class Script : FlowAction
{
    public const string Failed = "failed";

    // The token outlives the script by this margin: the sandbox may still be stopping it
    const int TokenMarginSeconds = 30;

    public override string Type => "action.script";

    protected override IReadOnlyList<FlowPin> DataInputs => [
        FlowPin.Code("source", "import json\nfrom tower import tower\n\nprint(json.dumps(tower.message['input']))\n"),
        FlowPin.Json("input"),
        FlowPin.Secret(),
    ];

    protected override IReadOnlyList<FlowPin> DataOutputs => [FlowPin.Text("output"), FlowPin.Json("result"), FlowPin.Text("errors")];

    protected override IReadOnlyList<string> ExecOutputs => [Then, Failed];

    public override async Task<string?> Execute(FlowStep step)
    {
        var run = step.Run;
        var message = new Dictionary<string, object?>
        {
            ["id"] = run.Line?.Id,
            ["event"] = run.Event,
            ["payload"] = run.Payload,
            ["input"] = await step.Value("input"),
            ["secret"] = run.SecretOf(step.Node),
            ["workspace"] = run.Workspace.Id,
            ["flow"] = new { id = run.Flow.Id, name = run.Flow.Name, node = step.Node.Id },
            ["manual"] = run.Manual,
        };

        var result = await RunInSandbox(run, await step.Text("source"), message);

        step.Output("output", JsonValue.Create(result.Output));
        step.Output("errors", JsonValue.Create(result.Errors));
        step.Output("result", ResultOf(result.Output));
        if (!result.IsSuccess)
        {
            step.Note($"{result.Status}: {Last(result.Errors)}");
            return Failed;
        }

        foreach (var next in result.Next.Take(Events.EventService.MaxNextEvents))
            await Emit(step, next);

        step.Note(Last(result.Output));
        return Then;
    }

    // The sandbox runs one script at a time for each user in each workspace. The token never enters the jail: the
    // sandbox relays the MCP calls of the script, adding it
    static async Task<SandboxRun> RunInSandbox(FlowExecution run, string source, object message)
    {
        var expiresAt = DateTime.UtcNow.AddSeconds(SandboxConfiguration.Resolve().TimeoutSeconds + TokenMarginSeconds);
        var (token, value) = await run.Tokens.CreateForFlow(run.Flow, expiresAt);
        try
        {
            return await run.Sandbox.Run($"u{run.Flow.User}-w{run.Workspace.Id}", "python", source, message, value);
        }
        catch (SandboxBusy busy)
        {
            throw new FlowNodeFailure($"the sandbox is busy: {busy.Message}");
        }
        finally
        {
            await run.Tokens.Revoke(token);
        }
    }

    static async Task Emit(FlowStep step, JsonElement next)
    {
        var type = next.TryGetProperty("type", out var given) && given.ValueKind == JsonValueKind.String ? given.GetString()! : "";
        var payload = next.TryGetProperty("payload", out var values) && values.ValueKind == JsonValueKind.Object ? JsonPayload.Of(values) : "{}";
        if (step.Run.Manual)
            return;

        if (await step.Run.Events.TriggerFromFlow(step.Run.Flow, step.Run.Line, type, payload) is { } refusal)
            throw new FlowNodeFailure(refusal);
    }

    static JsonNode? ResultOf(string output)
    {
        try
        {
            return JsonNode.Parse(output);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static string Last(string text) => text.TrimEnd().Split('\n')[^1];
}
