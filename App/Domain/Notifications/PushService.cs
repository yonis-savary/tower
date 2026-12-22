using System.Text.Json;
using System.Text.RegularExpressions;
using App.Domain.AccessKeys;
using App.Domain.Events;
using App.Domain.Workspaces;
using App.Helpers;
using App.Infrastructure.Push;
using App.Models;
using Cube.Data;
using Cube.Env.Logging;
using Microsoft.Extensions.Logging;

namespace App.Domain.Notifications;

// Push notifications: the browsers of each user in each workspace
public sealed partial class PushService(WorkspaceService workspaces, WorkspaceIconService icons)
{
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
        await PushSubscription.FindAsync(id) is { } subscription && subscription.Workspace == workspace
                                                                 && subscription.User == user
            ? subscription
            : null;


    // Enables a browser in one workspace: a known endpoint is updated there, never duplicated
    public async Task<PushSubscription> SaveSubscription(
        long workspace,
        long user,
        string endpoint,
        string p256dh,
        string auth,
        string contentEncoding,
        string? userAgent)
    {
        await ClaimBrowser(user, endpoint);
        var subscription = await PushSubscription.Select()
                               .Where("endpoint", endpoint)
                               .Where("workspace", workspace)
                               .FirstAsync()
                           ?? new PushSubscription
                           {
                               Endpoint = endpoint,
                               Workspace = workspace,
                               CreatedAt = DateTime.UtcNow,
                           };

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


    public async Task NotifyMember(Workspace workspace, long user, string title, string body, string tag, string url)
    {
        if (!IsEnabled || !await CanReceive(user, workspace.Id))
            return;

        var message = new Dictionary<string, object?>
        {
            ["title"] = Truncate(title, MaxTitleLength),
            ["body"] = Truncate(body, MaxBodyLength),
            ["tag"] = tag,
            ["url"] = url,
        };
        AddIcon(message, workspace);

        foreach (var subscription in await SubscriptionsOf(workspace.Id, user))
            await DeliverTo(subscription, message);
    }


    void AddIcon(Dictionary<string, object?> message, Workspace? workspace)
    {
        if (workspace is not null && icons.PublicPath(workspace) is { } path)
            message["icon"] = path;
    }


    async Task<bool> DeliverTo(PushSubscription subscription, object message)
    {
        var sender = PushSender.Instance;
        for (var attempt = 1;; attempt++)
        {
            PushResult result;
            try
            {
                result = await sender.Send(subscription, message);
            }
            catch (Exception exception)
            {
                Logger.Instance.LogWarning(
                    exception,
                    "Cannot send a push notification to {Subscription}",
                    subscription.Id);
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
                Logger.Instance.LogWarning(
                    "The push service refused a notification to {Subscription} with {Status}",
                    subscription.Id,
                    result.Status);
                return false;
            }

            await sender.Wait(Math.Max(1, Math.Min(result.RetryAfter ?? (1 << attempt), MaxWaitSeconds)));
        }
    }


    // Only a member of the workspace at the time of sending, whose account is active
    async Task<bool> CanReceive(long user, long workspace) =>
        await User.FindAsync(user) is { DisabledAt: null } && await workspaces.IsMember(user, workspace);


    static string Truncate(string text, int length)
    {
        text = Whitespace()
            .Replace(text, " ")
            .Trim();
        return text.Length <= length ? text : $"{text[..(length - 1)].TrimEnd()}…";
    }


    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
