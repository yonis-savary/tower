using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using App.Domain.Events;
using App.Domain.Workspaces;
using App.Models;
using Cube.Data;
using Cube.Security;
using Cube.Web.Http;

namespace App.Domain.Webhooks;

public sealed partial class WebhookService(EventService events, WorkspaceSignals signals, WebhookRateLimiter rateLimiter)
{
    public const string HeaderSecret = "X-Tower-Secret";

    // `sha256=<HMAC-SHA256 of the body>`: GitHub sends the first, Bitbucket the second
    public static readonly IReadOnlyList<string> HeadersSignature = ["X-Hub-Signature-256", "X-Hub-Signature"];

    public const string CallAccepted = "accepted";
    public const string CallUnauthorized = "unauthorized";
    public const string CallDisabled = "disabled";
    public const string CallInvalid = "invalid";
    public const string CallExpired = "expired";
    public const string CallThrottled = "throttled";

    public const int MaxEvents = 20;
    public const int MaxEventLength = 100;
    public const int MaxPayloadBytes = 32768;

    const int PageSize = 50;
    const int MaxUserAgentLength = 255;

    [GeneratedRegex(@"^[a-z0-9_-]+(\.[a-z0-9_-]+)*$")]
    public static partial Regex EventPattern();

    // Oldest first, without the webhooks of the beacons
    public Task<Bunch<Webhook>> ListFor(long workspace) =>
        Webhook.Select()
            .Where("workspace", workspace)
            .Where("beacon", null)
            .Order("id", "ASC")
            .ToBunchAsync();

    public async Task<Webhook?> Find(long workspace, long id) =>
        await Webhook.FindAsync(id) is { } webhook && webhook.Workspace == workspace && webhook.Beacon is null ? webhook : null;

    public Task<Webhook?> FindByUuid(string uuid) =>
        Webhook.FindWhereAsync(new Dictionary<string, object?> { ["uuid"] = uuid.ToLowerInvariant() });

    // An unsecured webhook has no secret, its address alone triggers it. The secret is only given back here
    public async Task<(Webhook Webhook, string? Secret)> Create(long workspace, string name, IEnumerable<string> types, bool secured = true, long? beacon = null)
    {
        var secret = secured ? NewSecret() : null;
        var webhook = await new Webhook
        {
            Workspace = workspace,
            Name = name,
            Uuid = Guid.NewGuid().ToString(),
            Secret = secret is null ? null : Encryption.Encrypt(secret),
            Events = Unique(types),
            Enabled = true,
            Secured = secured,
            Beacon = beacon,
            CreatedAt = DateTime.UtcNow,
        }.SaveAsync();

        return (webhook, secret);
    }

    public Task<Webhook> Update(Webhook webhook, string name, IEnumerable<string> types, bool enabled)
    {
        webhook.Name = name;
        webhook.Events = Unique(types);
        webhook.Enabled = enabled;
        return webhook.SaveAsync();
    }

    // The previous secret stops working at once
    public async Task<string> RegenerateSecret(Webhook webhook)
    {
        if (!webhook.Secured)
            throw new InvalidOperationException($"The webhook [{webhook.Id}] is unsecured: it has no secret to regenerate");

        var secret = NewSecret();
        webhook.Secret = Encryption.Encrypt(secret);
        await webhook.SaveAsync();
        return secret;
    }

    // The events it triggered stay in the history
    public async Task Delete(Webhook webhook)
    {
        await WebhookCall.Delete().Where("webhook", webhook.Id).ExecuteAsync();
        await Webhook.DeleteIdAsync(webhook.Id);
    }

    // Once accepted, each event of the webhook is triggered with the body as payload. The webhook of a beacon stops
    // with it, and takes a limited number of calls a minute
    public async Task<WebhookCall> Receive(Webhook webhook, Request request)
    {
        if (!IsAuthenticated(webhook, request))
            return await Trace(webhook, request, CallUnauthorized);

        var beacon = webhook.Beacon is { } beaconId ? await Beacon.FindAsync(beaconId) : null;
        if (beacon is { IsExpired: true })
            return await Trace(webhook, request, CallExpired);
        if (beacon is not null && !(await rateLimiter.AttemptAsync(webhook.Uuid)).Allowed)
            return await Trace(webhook, request, CallThrottled);
        if (!webhook.Enabled)
            return await Trace(webhook, request, CallDisabled, request.Body);
        if (PayloadOf(request) is not { } payload)
            return await Trace(webhook, request, CallInvalid, request.Body);

        var call = await Trace(webhook, request, CallAccepted, request.Body);
        webhook.LastCalledAt = DateTime.UtcNow;
        await webhook.SaveAsync();

        foreach (var type in webhook.EventTypes)
            await events.TriggerFromWebhook(webhook.Workspace, webhook.Id, webhook.Name, type, payload, beacon);

        return call;
    }

    // Newest first, by pages
    public Task<Bunch<WebhookCall>> Calls(Webhook webhook, long? before = null) =>
        WebhookCall.Select()
            .Where("webhook", webhook.Id)
            .When(before is not null, query => query.Where("id", before, "<"))
            .Order("id", "DESC")
            .WithLimit(PageSize)
            .ToBunchAsync();

    // Newest first, with their webhook
    public async Task<Bunch<WebhookCall>> RefusedCalls(long workspace, int limit)
    {
        var webhooks = (await ListFor(workspace)).Select(webhook => (object?)webhook.Id).ToList();

        return await WebhookCall.Select(["_webhook"])
            .WhereIn("webhook", webhooks)
            .Where("status", CallAccepted, "<>")
            .Order("id", "DESC")
            .WithLimit(limit)
            .ToBunchAsync();
    }

    // The secret as is, or a signature of the body made with it. An unsecured webhook accepts any call to its address
    static bool IsAuthenticated(Webhook webhook, Request request)
    {
        if (!webhook.Secured)
            return true;

        var secret = Encryption.Decrypt(webhook.Secret!);
        if (request.GetHeader(HeaderSecret) is { } given)
            return FixedTimeEquals(secret, given.Trim());

        foreach (var header in HeadersSignature)
        {
            if (request.GetHeader(header) is not { } signature)
                continue;

            var expected = "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), request.RawBody));
            return FixedTimeEquals(expected, signature.Trim().ToLowerInvariant());
        }

        return false;
    }

    // `{}` for an empty body; null when the body is anything but a JSON object, or too big
    static string? PayloadOf(Request request)
    {
        if (request.Body.Trim() == "")
            return "{}";
        if (request.RawBody.Length > MaxPayloadBytes)
            return null;

        try
        {
            using var document = JsonDocument.Parse(request.Body);
            return document.RootElement.ValueKind == JsonValueKind.Object ? request.Body : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    async Task<WebhookCall> Trace(Webhook webhook, Request request, string status, string? body = null)
    {
        var userAgent = request.GetHeader("User-Agent");
        var call = await new WebhookCall
        {
            Webhook = webhook.Id,
            Status = status,
            Ip = request.GetClientIp(),
            UserAgent = string.IsNullOrEmpty(userAgent) ? null : Truncated(userAgent, MaxUserAgentLength),
            Payload = string.IsNullOrEmpty(body) ? null : CutToBytes(body, MaxPayloadBytes),
            CreatedAt = DateTime.UtcNow,
        }.SaveAsync();

        // An accepted call signals through the events it triggers, and the webhooks of a beacon are not shown
        if (status != CallAccepted && webhook.Beacon is null)
            await signals.Send(webhook.Workspace, WorkspaceSignals.WebhookRefused, new Dictionary<string, object?> { ["webhook"] = webhook.Id });

        return call;
    }

    static bool FixedTimeEquals(string expected, string given) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(given));

    static string Truncated(string value, int maxCharacters)
    {
        var info = new StringInfo(value);
        return info.LengthInTextElements <= maxCharacters ? value : info.SubstringByTextElements(0, maxCharacters);
    }

    static string CutToBytes(string value, int maxBytes)
    {
        if (Encoding.UTF8.GetByteCount(value) <= maxBytes)
            return value;

        var length = 0;
        var bytes = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > maxBytes)
                break;

            bytes += rune.Utf8SequenceLength;
            length += rune.Utf16SequenceLength;
        }

        return value[..length];
    }

    static List<string> Unique(IEnumerable<string> types) => [.. types.Distinct()];

    static string NewSecret() => "whsec_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
