using System.Text.Json;
using System.Text.RegularExpressions;
using App.Domain.AccessKeys;
using App.Domain.Events;
using App.Domain.Workspaces;
using App.Helpers;
using App.Models;
using App.Push;
using Cube.Data;
using Cube.Env.Logging;
using Microsoft.Extensions.Logging;

namespace App.Domain.Notifications;

// Push notifications: the browsers of each user in each workspace, and the rules saying which events reach them
public sealed partial class PushService(AccessKeyService keys, WorkspaceService workspaces, WorkspaceIconService icons)
{
    public const int MaxTemplateLength = 200;
    public const int MaxTitleLength = 100;
    public const int MaxBodyLength = 300;
    public const int MaxAttempts = 3;
    public const int MaxWaitSeconds = 10;

    static PushConfiguration Configuration => PushConfiguration.Resolve();

    public bool IsEnabled => Configuration.IsEnabled;

    public string? PublicKey => IsEnabled ? Configuration.PublicKey : null;

    // The browsers of this user enabled in this workspace, oldest first
    public Task<Bunch<PushSubscription>> SubscriptionsOf(long workspace, long user) =>
        PushSubscription.Select()
            .Where("workspace", workspace)
            .Where("user", user)
            .Order("id", "ASC")
            .ToBunchAsync();

    public async Task<PushSubscription?> FindSubscription(long workspace, long user, long id) =>
        await PushSubscription.FindAsync(id) is { } subscription && subscription.Workspace == workspace && subscription.User == user ? subscription : null;

    // Enables a browser in one workspace: a known endpoint is updated there, never duplicated
    public async Task<PushSubscription> SaveSubscription(long workspace, long user, string endpoint, string p256dh, string auth, string contentEncoding, string? userAgent)
    {
        await ClaimBrowser(user, endpoint);
        var subscription = await PushSubscription.Select()
            .Where("endpoint", endpoint)
            .Where("workspace", workspace)
            .FirstAsync()
            ?? new PushSubscription { Endpoint = endpoint, Workspace = workspace, CreatedAt = DateTime.UtcNow };

        subscription.User = user;
        subscription.P256dh = p256dh;
        subscription.Auth = auth;
        subscription.ContentEncoding = contentEncoding;
        subscription.UserAgent = userAgent is null ? null : userAgent.Length > 255 ? userAgent[..255] : userAgent;

        return await subscription.SaveAsync();
    }

    // A browser belongs to the last user logged in on it: what someone else enabled there is dropped, rather than
    // sending them their notifications
    public Task ClaimBrowser(long user, string endpoint) =>
        PushSubscription.Delete()
            .Where("endpoint", endpoint)
            .Where("user", user, "<>")
            .ExecuteAsync();

    public Task DeleteSubscription(PushSubscription subscription) => PushSubscription.DeleteIdAsync(subscription.Id);

    // False when the browser did not accept it
    public async Task<bool> SendTest(PushSubscription subscription, string title, string body)
    {
        var message = new Dictionary<string, object?>
        {
            ["title"] = Truncate(title, MaxTitleLength),
            ["body"] = Truncate(body, MaxBodyLength),
            ["tag"] = "test",
            ["url"] = "/automation?tab=notifications",
        };
        AddIcon(message, await Workspace.FindAsync(subscription.Workspace));

        return await DeliverTo(subscription, message);
    }

    // The rules of this user in this workspace, oldest first
    public Task<Bunch<NotificationRule>> RulesOf(long workspace, long user) =>
        NotificationRule.Select()
            .Where("workspace", workspace)
            .Where("user", user)
            .Order("id", "ASC")
            .ToBunchAsync();

    public async Task<NotificationRule?> FindRule(long workspace, long user, long id) =>
        await NotificationRule.FindAsync(id) is { } rule && rule.Workspace == workspace && rule.User == user ? rule : null;

    // `title` and `body` are templates, null or empty for the default text
    public Task<NotificationRule> CreateRule(long workspace, long user, string name, IEnumerable<string> listen, string? title, string? body) =>
        Fill(new NotificationRule { Workspace = workspace, User = user, Enabled = true, CreatedAt = DateTime.UtcNow }, name, listen, title, body).SaveAsync();

    public Task<NotificationRule> UpdateRule(NotificationRule rule, string name, IEnumerable<string> listen, string? title, string? body, bool enabled)
    {
        rule.Enabled = enabled;
        return Fill(rule, name, listen, title, body).SaveAsync();
    }

    public Task DeleteRule(NotificationRule rule) => NotificationRule.DeleteIdAsync(rule.Id);

    // Asked for every event: it is only queued when a rule of the workspace may want it
    public async Task<bool> MayNotify(long workspace) =>
        IsEnabled && await NotificationRule.ExistsWhereAsync(new Dictionary<string, object?> { ["workspace"] = workspace, ["enabled"] = true });

    // Sends one notification per matching rule to every browser its user enabled in this workspace. The rules are read
    // again for each event: a change applies at once
    public async Task Deliver(QueuedEvent notification)
    {
        if (!IsEnabled || await Workspace.FindAsync(notification.Workspace) is not { } workspace)
            return;

        var rules = await NotificationRule.Select()
            .Where("workspace", workspace.Id)
            .Where("enabled", true)
            .Order("id", "ASC")
            .FetchAsync();

        foreach (var rule in rules)
        {
            if (!keys.Listens(rule.ListenPatterns, notification.Event) || !await CanReceive(rule.User, workspace.Id))
                continue;

            var (title, body) = Content(rule.Title, rule.Body, workspace.Name, notification.Event, notification.Payload);
            var message = new Dictionary<string, object?>
            {
                ["title"] = title,
                ["body"] = body,
                // A new notification of the same rule and event replaces the previous one
                ["tag"] = $"rule-{rule.Id}-{notification.Event}",
                ["url"] = $"/history?workspace={workspace.Id}&line={notification.History}",
            };
            AddIcon(message, workspace);

            foreach (var subscription in await SubscriptionsOf(workspace.Id, rule.User))
                await DeliverTo(subscription, message);
        }
    }

    void AddIcon(Dictionary<string, object?> message, Workspace? workspace)
    {
        if (workspace is not null && icons.PublicPath(workspace) is { } path)
            message["icon"] = path;
    }

    // The text of a notification: the title and the body are templates, with the placeholders of the connector handlers
    // ({event}, {workspace}, {payload.author.name}). A placeholder without a value stays as written; a template that
    // renders empty falls back to the default text
    public static (string Title, string Body) Content(string? title, string? body, string workspaceName, string @event, string payload)
    {
        JsonElement data;
        try
        {
            data = JsonPayload.Parse(payload);
        }
        catch (JsonException)
        {
            data = JsonPayload.Parse("{}");
        }
        if (data.ValueKind != JsonValueKind.Object)
            data = JsonPayload.Parse("{}");

        var values = new Dictionary<string, string> { ["event"] = @event, ["workspace"] = workspaceName, ["payload"] = JsonPayload.Of(data) };

        return (
            Truncate(Render(title, values, data) ?? $"{workspaceName} · {@event}", MaxTitleLength),
            Truncate(Render(body, values, data) ?? DefaultBody(data), MaxBodyLength));
    }

    // The value at a dotted path of the payload (`author.name`), an object or a list written as JSON
    public static string? ValueAt(JsonElement payload, string path)
    {
        var current = payload;
        foreach (var key in path.Split('.'))
        {
            if (current.ValueKind == JsonValueKind.Object && current.TryGetProperty(key, out var child))
                current = child;
            else if (current.ValueKind == JsonValueKind.Array && int.TryParse(key, out var index) && index >= 0 && index < current.GetArrayLength())
                current = current[index];
            else
                return null;
        }

        return current.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.String => current.GetString(),
            JsonValueKind.Object or JsonValueKind.Array => JsonPayload.Of(current),
            _ => current.GetRawText(),
        };
    }

    async Task<bool> DeliverTo(PushSubscription subscription, object message)
    {
        var sender = PushSender.Instance;
        for (var attempt = 1; ; attempt++)
        {
            PushResult result;
            try
            {
                result = await sender.Send(subscription, message);
            }
            catch (Exception exception)
            {
                Logger.Instance.LogWarning(exception, "Cannot send a push notification to {Subscription}", subscription.Id);
                return false;
            }

            if (result.IsSuccess)
            {
                subscription.LastSuccessAt = DateTime.UtcNow;
                await subscription.SaveAsync();
                return true;
            }
            if (result.IsGone)
            {
                await DeleteSubscription(subscription);
                return false;
            }
            if (!result.IsRetryable || attempt >= MaxAttempts)
            {
                Logger.Instance.LogWarning("The push service refused a notification to {Subscription} with {Status}", subscription.Id, result.Status);
                return false;
            }

            await sender.Wait(Math.Max(1, Math.Min(result.RetryAfter ?? (1 << attempt), MaxWaitSeconds)));
        }
    }

    // Only a member of the workspace at the time of sending, whose account is active
    async Task<bool> CanReceive(long user, long workspace) =>
        await User.FindAsync(user) is { DisabledAt: null } && await workspaces.IsMember(user, workspace);

    static string? Render(string? template, IReadOnlyDictionary<string, string> values, JsonElement payload)
    {
        if (template is null)
            return null;

        var text = Placeholder().Replace(template, match => PlaceholderValue(match.Groups[1].Value, values, payload) ?? match.Value);
        return text.Trim() == "" ? null : text;
    }

    static string? PlaceholderValue(string name, IReadOnlyDictionary<string, string> values, JsonElement payload) =>
        values.TryGetValue(name, out var value) ? value
            : name.StartsWith("payload.", StringComparison.Ordinal) ? ValueAt(payload, name["payload.".Length..])
            : null;

    // `payload.title` when there is one, else its first-level values
    static string DefaultBody(JsonElement payload)
    {
        if (ValueAt(payload, "title") is { } title && title.Trim() != "")
            return title;

        return string.Join(", ", payload.EnumerateObject().Select(property => $"{property.Name}: {ValueAt(payload, property.Name)}"));
    }

    static string Truncate(string text, int length)
    {
        text = Whitespace().Replace(text, " ").Trim();
        return text.Length <= length ? text : $"{text[..(length - 1)].TrimEnd()}…";
    }

    static NotificationRule Fill(NotificationRule rule, string name, IEnumerable<string> listen, string? title, string? body)
    {
        rule.Name = name;
        rule.Listen = listen.Distinct().Cast<object?>().ToList();
        rule.Title = TemplateOrDefault(title);
        rule.Body = TemplateOrDefault(body);
        return rule;
    }

    static string? TemplateOrDefault(string? template) => string.IsNullOrWhiteSpace(template) ? null : template.Trim();

    // The placeholders of the connector handlers: a name of letters, digits, dots and underscores
    [GeneratedRegex(@"\{([A-Za-z0-9_.]+)\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
