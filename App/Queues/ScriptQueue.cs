using System.Text.Json.Nodes;
using App.Domain.Events;
using App.Domain.Flows;
using App.Domain.Flows.Nodes;
using App.Infrastructure.Sandbox;
using App.Infrastructure.Security;
using App.Models;
using Cube.Env.Logging;
using Cube.Queues;
using Microsoft.Extensions.Logging;

namespace App.Queues;

public sealed record QueuedScript(
    long Flow,
    long Workspace,
    string Node,
    long? History,
    string Event,
    string Payload,
    string Input,
    string Source,
    string? SecretName,
    bool Manual);

// The async scripts of the flows: nothing waits for them, so what goes wrong is only logged
public sealed class ScriptQueue(
    FlowSecretService secrets,
    SandboxClient sandbox,
    ApiTokenService tokens,
    EventService events) : JobQueue<QueuedScript>
{
    public override async Task Handle(QueuedScript item)
    {
        if (await Flow.FindAsync(item.Flow) is not { } flow)
            return;

        var secret = item.SecretName is { } name ? await secrets.ValueFor(flow, name) : null;
        if (item.SecretName is not null && secret is null)
        {
            Logger.Instance.LogWarning(
                "The async script of node {Node} in flow {Flow} names the secret {Secret}, which no longer exists",
                item.Node,
                flow.Id,
                item.SecretName);
            return;
        }

        var line = item.History is { } id ? await History.FindAsync(id) : null;
        var message = Script.MessageOf(
            item.History,
            item.Event,
            JsonNode.Parse(item.Payload),
            JsonNode.Parse(item.Input),
            secret,
            item.Workspace,
            flow,
            item.Node,
            item.Manual);
        SandboxRun result;
        try
        {
            result = await Script.RunInSandbox(sandbox, tokens, flow, item.Workspace, item.Source, message);
        }
        catch (SandboxBusy busy)
        {
            Logger.Instance.LogWarning(
                "The async script of node {Node} in flow {Flow} did not run, the sandbox is busy: {Reason}",
                item.Node,
                flow.Id,
                busy.Message);
            return;
        }

        if (!result.IsSuccess)
        {
            Logger.Instance.LogWarning(
                "The async script of node {Node} in flow {Flow} ended {Status}",
                item.Node,
                flow.Id,
                result.Status);
            return;
        }

        if (!item.Manual && await Script.Emit(events, flow, line, result.Next) is { } refusal)
            Logger.Instance.LogWarning(
                "An event of the async script of node {Node} in flow {Flow} was refused: {Reason}",
                item.Node,
                flow.Id,
                refusal);
    }
}
