using System.Text.Json;
using App.Domain.AccessKeys;
using App.Domain.Histories;
using App.Helpers;
using App.Models;
using App.Sandbox;
using Cube.Data;

namespace App.Domain.LiveHandlers;

// The live handlers of each user in each workspace: run by Tower in the sandbox for the events they listen to, in the
// order of their positions
public sealed class LiveHandlerService(AccessKeyService keys, HistoryService history)
{
    public const string LanguageJson = "json";
    public const string LanguagePython = "python";
    public static readonly IReadOnlyList<string> Languages = [LanguageJson, LanguagePython];

    public const int MaxSourceBytes = 65536;
    public const int MaxConfigBytes = 16384;
    public const int MaxHandlers = 50;
    public const int KeptVersions = 50;
    public const int RunPageSize = 50;

    public Task<Bunch<LiveHandler>> HandlersOf(long workspace, long user) =>
        LiveHandler.Select()
            .Where("workspace", workspace)
            .Where("user", user)
            .Order("position", "ASC")
            .Order("id", "ASC")
            .ToBunchAsync();

    public Task<LiveHandler?> Find(long workspace, long user, long id) =>
        LiveHandler.FindWhereAsync(new Dictionary<string, object?> { ["id"] = id, ["workspace"] = workspace, ["user"] = user });

    public async Task<int> CountOf(long workspace, long user) =>
        (int)await LiveHandler.Select()
            .Where("workspace", workspace)
            .Where("user", user)
            .CountAsync();

    // Placed after the other handlers of the user
    public async Task<LiveHandler> Create(long workspace, long user, LiveHandlerContent content, bool enabled)
    {
        var now = DateTime.UtcNow;
        var handler = Fill(new LiveHandler
        {
            Workspace = workspace,
            User = user,
            Position = await CountOf(workspace, user),
            Enabled = enabled,
            Version = 1,
            CreatedAt = now,
        }, content);
        await handler.SaveAsync();

        await SaveVersion(handler);
        await history.Log(workspace, "live_handler.created", new Dictionary<string, object?> { ["name"] = handler.Name, ["language"] = handler.Language }, user: user);

        return handler;
    }

    // A change of content makes a new version; `enabled` null keeps the state
    public async Task<LiveHandler> Update(LiveHandler handler, LiveHandlerContent content, bool? enabled)
    {
        var changed = !content.SameAs(ContentOf(handler));
        if (changed)
        {
            Fill(handler, content);
            handler.Version++;
        }

        var toggled = enabled is not null && enabled != handler.Enabled;
        if (toggled)
            handler.Enabled = enabled!.Value;
        if (!changed && !toggled)
            return handler;

        await handler.SaveAsync();
        if (changed)
        {
            await SaveVersion(handler);
            await history.Log(handler.Workspace, "live_handler.updated", new Dictionary<string, object?> { ["name"] = handler.Name, ["version"] = handler.Version }, user: handler.User);
        }
        if (toggled)
            await history.Log(handler.Workspace, enabled!.Value ? "live_handler.enabled" : "live_handler.disabled", new Dictionary<string, object?> { ["name"] = handler.Name }, user: handler.User);

        return handler;
    }

    // As a new version: nothing is lost
    public async Task<LiveHandler> Restore(LiveHandler handler, LiveHandlerVersion version)
    {
        var restored = await Update(handler, ContentOf(version), null);
        await history.Log(handler.Workspace, "live_handler.restored", new Dictionary<string, object?>
        {
            ["name"] = handler.Name,
            ["from"] = version.Version,
            ["version"] = restored.Version,
        }, user: handler.User);

        return restored;
    }

    // `order` lists the ids of every handler of the user once, first to run first. False otherwise
    public async Task<bool> Reorder(long workspace, long user, IReadOnlyList<long> order)
    {
        var handlers = (await HandlersOf(workspace, user)).ToList();
        if (order.Count != handlers.Count || order.Distinct().Count() != order.Count || handlers.Any(handler => !order.Contains(handler.Id)))
            return false;

        foreach (var handler in handlers)
        {
            handler.Position = order.ToList().IndexOf(handler.Id);
            await handler.SaveAsync();
        }

        return true;
    }

    public async Task Delete(LiveHandler handler)
    {
        await DeleteRows(handler.Id);
        await CompactPositions(handler.Workspace, handler.User);
        await history.Log(handler.Workspace, "live_handler.deleted", new Dictionary<string, object?> { ["name"] = handler.Name }, user: handler.User);
    }

    // `user` keeps the handlers of the other members
    public async Task DeleteAllOf(long workspace, long? user = null)
    {
        var handlers = await LiveHandler.Select()
            .Where("workspace", workspace)
            .When(user is not null, query => query.Where("user", user))
            .FetchAsync();

        foreach (var handler in handlers)
            await DeleteRows(handler.Id);
    }

    public static LiveHandlerContent ContentOf(LiveHandler handler) =>
        new(handler.Name, handler.Language, handler.Source, ConfigOf(handler.Config), handler.ListenPatterns);

    public static LiveHandlerContent ContentOf(LiveHandlerVersion version) =>
        new(version.Name, version.Language, version.Source, ConfigOf(version.Config), version.ListenPatterns);

    public Task<Bunch<LiveHandlerVersion>> VersionsOf(LiveHandler handler) =>
        LiveHandlerVersion.Select()
            .Where("live_handler", handler.Id)
            .Order("version", "DESC")
            .ToBunchAsync();

    public Task<LiveHandlerVersion?> FindVersion(LiveHandler handler, long version) =>
        LiveHandlerVersion.FindWhereAsync(new Dictionary<string, object?> { ["live_handler"] = handler.Id, ["version"] = version });

    // Newest first: `before` (a run id) reads the next page
    public Task<Bunch<LiveHandlerRun>> RunsOf(LiveHandler handler, long? before, string? status) =>
        LiveHandlerRun.Select()
            .Where("live_handler", handler.Id)
            .When(before is not null, query => query.Where("id", before, "<"))
            .When(status is not null, query => query.Where("status", status))
            .Order("id", "DESC")
            .WithLimit(RunPageSize)
            .ToBunchAsync();

    public Task<LiveHandlerRun?> LastRunOf(LiveHandler handler) =>
        LiveHandlerRun.Select()
            .Where("live_handler", handler.Id)
            .Order("id", "DESC")
            .FirstAsync();

    public Task<bool> HasRunFor(LiveHandler handler, long history) =>
        LiveHandlerRun.ExistsWhereAsync(new Dictionary<string, object?> { ["live_handler"] = handler.Id, ["history"] = history });

    public Task<LiveHandlerRun?> FindRun(LiveHandler handler, long run) =>
        LiveHandlerRun.FindWhereAsync(new Dictionary<string, object?> { ["id"] = run, ["live_handler"] = handler.Id });

    // Asked for every event: it is only queued when the sandbox can run a handler listening to it
    public async Task<bool> MayRun(long workspace, string @event) =>
        SandboxConfiguration.Resolve().IsEnabled && (await ListeningHandlers(workspace, @event)).Count > 0;

    // The enabled handlers listening to this event, those of each user in their order
    public async Task<IReadOnlyList<LiveHandler>> ListeningHandlers(long workspace, string @event)
    {
        var enabled = await LiveHandler.Select()
            .Where("workspace", workspace)
            .Where("enabled", true)
            .Order("user", "ASC")
            .Order("position", "ASC")
            .Order("id", "ASC")
            .FetchAsync();

        return [.. enabled.Where(handler => keys.Listens(handler.ListenPatterns, @event))];
    }

    // Always a JSON object, `{}` for anything else
    public static string ConfigOf(string? config)
    {
        try
        {
            return config is not null && JsonPayload.Parse(config) is { ValueKind: JsonValueKind.Object } found ? JsonPayload.Of(found) : "{}";
        }
        catch (JsonException)
        {
            return "{}";
        }
    }

    public Task PurgeExpiredRuns(HistoryConfiguration configuration) =>
        LiveHandlerRun.Delete()
            .Where("created_at", DateTime.UtcNow.AddDays(-configuration.RetentionDays), "<")
            .ExecuteAsync();

    static LiveHandler Fill(LiveHandler handler, LiveHandlerContent content)
    {
        handler.Name = content.Name;
        handler.Language = content.Language;
        handler.Source = content.Source;
        handler.Config = ConfigOf(content.Config);
        handler.Listen = content.Listen.Distinct().Cast<object?>().ToList();
        handler.UpdatedAt = DateTime.UtcNow;
        return handler;
    }

    static async Task SaveVersion(LiveHandler handler)
    {
        await new LiveHandlerVersion
        {
            LiveHandler = handler.Id,
            Version = handler.Version,
            Name = handler.Name,
            Language = handler.Language,
            Source = handler.Source,
            Config = handler.Config,
            Listen = handler.ListenPatterns.Cast<object?>().ToList(),
            User = handler.User,
            // Written by an agent through an API token
            Origin = HistoryActor.Instance.TokenName is not null ? HistoryService.OriginMcp : HistoryService.OriginUser,
            CreatedAt = DateTime.UtcNow,
        }.SaveAsync();

        await LiveHandlerVersion.Delete()
            .Where("live_handler", handler.Id)
            .Where("version", handler.Version - KeptVersions, "<=")
            .ExecuteAsync();
    }

    static async Task DeleteRows(long handler)
    {
        await LiveHandlerRun.Delete().Where("live_handler", handler).ExecuteAsync();
        await LiveHandlerVersion.Delete().Where("live_handler", handler).ExecuteAsync();
        await ApiToken.Delete().Where("live_handler", handler).ExecuteAsync();
        await LiveHandler.Delete().Where("id", handler).ExecuteAsync();
    }

    async Task CompactPositions(long workspace, long user)
    {
        var position = 0;
        foreach (var handler in await HandlersOf(workspace, user))
        {
            if (handler.Position != position)
            {
                handler.Position = position;
                await handler.SaveAsync();
            }
            position++;
        }
    }
}
