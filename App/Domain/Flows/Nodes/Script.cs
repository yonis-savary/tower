using System.Text.Json;
using System.Text.Json.Nodes;
using App.Domain.Events;
using App.Helpers;
using App.Infrastructure.Sandbox;
using App.Infrastructure.Security;
using App.Models;
using App.Queues;

namespace App.Domain.Flows.Nodes;

// A Python script run in the sandbox: it reads {event, payload, input, secret, workspace, flow} on its standard input,
// `result` is its standard output read as JSON, and what it sends with `tower.emit()` is emitted. An `async` script is
// queued instead: the run goes on at once, without its outputs
public sealed class Script : FlowAction
{
    public const string Failed = "failed";

    // The token outlives the script by this margin: the sandbox may still be stopping it
    const int TokenMarginSeconds = 30;

    public override string Type => "action.script";

    protected override IReadOnlyList<FlowPin> DataInputs =>
    [
        FlowPin.Code("source", "import json\nfrom tower import tower\n\nprint(json.dumps(tower.message['input']))\n"),
        FlowPin.Json("input"),
        FlowPin.Secret(),
        FlowPin.BooleanSetting("async"),
    ];

    protected override IReadOnlyList<FlowPin> DataOutputs =>
        [FlowPin.Text("output"), FlowPin.Json("result"), FlowPin.Text("errors")];

    protected override IReadOnlyList<string> ExecOutputs => [Then, Failed];


    public override async Task<string?> Execute(FlowStep step)
    {
        var run = step.Run;
        var (source, input) = (await step.Text("source"), await step.Value("input"));

        if (await step.Boolean("async"))
        {
            // The secret is read again when the script runs: the queue never holds its value
            await Inject<ScriptQueue>()
                .PushAsync(
                    new QueuedScript(
                        run.Flow.Id,
                        run.Workspace.Id,
                        step.Node.Id,
                        run.Line?.Id,
                        run.Event,
                        JsonPayload.Of(run.Payload),
                        JsonPayload.Of(input),
                        source,
                        FlowNodeType.Find(step.Node.Type)!.SecretNameOf(step.Node),
                        run.Manual));
            step.Note("started in the background");
            return Then;
        }

        var message = MessageOf(
            run.Line?.Id,
            run.Event,
            run.Payload,
            input,
            run.SecretOf(step.Node),
            run.Workspace.Id,
            run.Flow,
            step.Node.Id,
            run.Manual);
        SandboxRun result;
        try
        {
            result = await RunInSandbox(run.Sandbox, run.Tokens, run.Flow, run.Workspace.Id, source, message);
        }
        catch (SandboxBusy busy)
        {
            throw new FlowNodeFailure($"the sandbox is busy: {busy.Message}");
        }

        step.Output("output", JsonValue.Create(result.Output));
        step.Output("errors", JsonValue.Create(result.Errors));
        step.Output("result", ResultOf(result.Output));
        if (!result.IsSuccess)
        {
            step.Note($"{result.Status}: {Last(result.Errors)}");
            return Failed;
        }

        if (!run.Manual && await Emit(run.Events, run.Flow, run.Line, result.Next) is { } refusal)
            throw new FlowNodeFailure(refusal);

        step.Note(Last(result.Output));
        return Then;
    }


    public static Dictionary<string, object?> MessageOf(
        long? line,
        string @event,
        JsonNode? payload,
        JsonNode? input,
        string? secret,
        long workspace,
        Flow flow,
        string node,
        bool manual) =>
        new()
        {
            ["id"] = line,
            ["event"] = @event,
            ["payload"] = payload,
            ["input"] = input,
            ["secret"] = secret,
            ["workspace"] = workspace,
            ["flow"] = new
            {
                id = flow.Id,
                name = flow.Name,
                node,
            },
            ["manual"] = manual,
        };


    // The sandbox runs one script at a time for each user in each workspace. The token never enters the jail: the
    // sandbox relays the MCP calls of the script, adding it
    public static async Task<SandboxRun> RunInSandbox(
        SandboxClient sandbox,
        ApiTokenService tokens,
        Flow flow,
        long workspace,
        string source,
        object message)
    {
        var expiresAt = DateTime.UtcNow.AddSeconds(SandboxConfiguration.Resolve().TimeoutSeconds + TokenMarginSeconds);
        var (token, value) = await tokens.CreateForFlow(flow, expiresAt);
        try
        {
            return await sandbox.Run($"u{flow.User}-w{workspace}", "python", source, message, value);
        }
        finally
        {
            await tokens.Revoke(token);
        }
    }


    // The first refusal stops the events that follow it
    public static async Task<string?> Emit(EventService events, Flow flow, History? line, IEnumerable<JsonElement> next)
    {
        foreach (var emitted in next.Take(EventService.MaxNextEvents))
        {
            var type = emitted.TryGetProperty("type", out var given) && given.ValueKind == JsonValueKind.String
                ? given.GetString()!
                : "";
            var payload = emitted.TryGetProperty("payload", out var values) && values.ValueKind == JsonValueKind.Object
                ? JsonPayload.Of(values)
                : "{}";
            if (await events.TriggerFromFlow(flow, line, type, payload) is { } refusal)
                return refusal;
        }

        return null;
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
