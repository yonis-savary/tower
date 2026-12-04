using System.Text;
using System.Text.Json;
using App.Domain.Events;
using App.Domain.Workspaces;
using App.Helpers;
using App.Models;
using App.Sandbox;
using App.Security;
using Cube.Env.Logging;
using Microsoft.Extensions.Logging;

namespace App.Domain.LiveHandlers;

public sealed class LiveHandlerRunner(
    LiveHandlerService handlers,
    SandboxClient sandbox,
    ApiTokenService tokens,
    EventService events,
    WorkspaceService workspaces,
    WorkspaceSignals signals)
{
    const int MaxStoredBytes = 65535;

    // The token outlives the run by this margin: the sandbox may still be stopping it
    const int TokenMarginSeconds = 30;

    // Delivered again after a busy sandbox: the handlers that already ran for the event are skipped. Throws SandboxBusy
    // unless `giveUpWhenBusy`, which records the run as unavailable instead
    public async Task Deliver(QueuedEvent queued, bool giveUpWhenBusy)
    {
        var line = await History.FindAsync(queued.History);
        foreach (var handler in await handlers.ListeningHandlers(queued.Workspace, queued.Event))
        {
            if (!await OwnerCanRun(handler) || await handlers.HasRunFor(handler, queued.History))
                continue;

            var run = await Run(handler, queued.Event, JsonPayload.Parse(queued.Payload), line, manual: false, giveUpWhenBusy);
            if (run.Status == SandboxRun.Succeeded && line is not null)
                await events.TriggerFromLiveHandler(handler, line, NextOf(run));
        }
    }

    // Even when paused or not listening to this type: its next events are reported, never sent. Throws SandboxBusy
    public Task<LiveHandlerRun> RunManually(LiveHandler handler, string @event, JsonElement payload) =>
        Run(handler, @event, payload, null, manual: true, giveUpWhenBusy: false);

    async Task<LiveHandlerRun> Run(LiveHandler handler, string @event, JsonElement payload, History? line, bool manual, bool giveUpWhenBusy)
    {
        var message = new Dictionary<string, object?>
        {
            ["id"] = line?.Id,
            ["event"] = @event,
            ["payload"] = payload,
            ["workspace"] = handler.Workspace,
            ["config"] = JsonPayload.Parse(LiveHandlerService.ConfigOf(handler.Config)),
            ["handler"] = new { id = handler.Id, name = handler.Name, version = handler.Version },
            ["manual"] = manual,
        };
        // The sandbox runs one handler at a time for each user in each workspace
        var pair = $"u{handler.User}-w{handler.Workspace}";
        var expiresAt = DateTime.UtcNow.AddSeconds(SandboxConfiguration.Resolve().TimeoutSeconds + TokenMarginSeconds);

        var (token, value) = await tokens.CreateForLiveHandler(handler, expiresAt);
        SandboxRun result;
        try
        {
            result = await RunInSandbox(pair, handler, message, value, giveUpWhenBusy);
        }
        finally
        {
            await tokens.Revoke(token);
        }

        var run = await new LiveHandlerRun
        {
            LiveHandler = handler.Id,
            Version = handler.Version,
            History = line?.Id,
            Event = @event,
            Manual = manual,
            Status = result.Status,
            ExitCode = result.ExitCode,
            Output = Cut(result.Output),
            Errors = Cut(result.Errors),
            Next = result.Next.Count > 0 ? JsonPayload.Of(result.Next) : null,
            DurationMs = result.DurationMs,
            CreatedAt = DateTime.UtcNow,
        }.SaveAsync();

        await signals.Send(handler.Workspace, WorkspaceSignals.LiveHandlerRan, new Dictionary<string, object?>
        {
            ["handler"] = handler.Id,
            ["run"] = run.Id,
            ["status"] = run.Status,
        });

        return run;
    }

    // As stored with the run
    public static IReadOnlyList<JsonElement> NextOf(LiveHandlerRun run)
    {
        if (run.Next is null)
            return [];

        try
        {
            return JsonPayload.Parse(run.Next) is { ValueKind: JsonValueKind.Array } next ? [.. next.EnumerateArray()] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    // Only an active member of the workspace has their handlers run
    async Task<bool> OwnerCanRun(LiveHandler handler) =>
        await User.FindAsync(handler.User) is { DisabledAt: null } && await workspaces.IsMember(handler.User, handler.Workspace);

    async Task<SandboxRun> RunInSandbox(string pair, LiveHandler handler, object message, string token, bool giveUpWhenBusy)
    {
        try
        {
            return await sandbox.Run(pair, handler.Language, handler.Source, message, token);
        }
        catch (SandboxBusy busy) when (giveUpWhenBusy)
        {
            Logger.Instance.LogWarning("Live handler {Handler} not run, the sandbox stayed busy: {Reason}", handler.Id, busy.Message);
            return SandboxRun.NotRun(busy.Message);
        }
    }

    // At most MaxStoredBytes of UTF-8, never cutting a character in two
    static string Cut(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) <= MaxStoredBytes)
            return text;

        var length = 0;
        var bytes = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > MaxStoredBytes)
                break;
            bytes += rune.Utf8SequenceLength;
            length += rune.Utf16SequenceLength;
        }

        return text[..length];
    }
}
