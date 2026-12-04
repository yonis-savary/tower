using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using App.Domain.Histories;
using App.Domain.Webhooks;
using App.Domain.Workspaces;
using App.Models;
using Cube.Testing;
using Cube.Web.Http;
using Tests.Support;

namespace Tests.Controllers;

public sealed class WebhookControllerTest : TowerTestCase
{
    async Task<JsonElement> CreateWebhook(params string[] events) =>
        (await PostJson("/api/webhooks", new { name = "CI", events = events.Length == 0 ? ["deploy.start", "notify.me"] : events })).AssertCreated().Json();

    // A call from an external service: a raw body, no session
    Task<ResponseAssert> Call(string uuid, string body, Dictionary<string, string>? headers = null) =>
        Send(new Request("POST", $"/api/hooks/{uuid}", headers: new Dictionary<string, string>(headers ?? []) { ["Content-Type"] = "application/json" }, body: body));

    static Dictionary<string, string> Secret(string secret) => new() { [WebhookService.HeaderSecret] = secret };

    static string Signature(string body, string secret) =>
        "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body)));

    static string UuidOf(JsonElement created) => created.GetProperty("webhook").GetProperty("uuid").GetString()!;

    static long IdOf(JsonElement created) => created.GetProperty("webhook").GetProperty("id").GetInt64();

    static string SecretOf(JsonElement created) => created.GetProperty("secret").GetString()!;

    static List<string?> Statuses(JsonElement calls) => [.. calls.EnumerateArray().Select(call => call.GetProperty("status").GetString())];

    [Fact]
    public async Task TheManagementRequiresAuthentication()
    {
        (await Get("/api/webhooks")).AssertUnauthorized();
        (await PostJson("/api/webhooks", new { name = "CI", events = new[] { "a.b" } })).AssertUnauthorized();
        (await Get("/api/webhooks/refused-calls")).AssertUnauthorized();
    }

    [Fact]
    public async Task TheCreationGivesTheSecretOnce()
    {
        await LoginAs();
        var created = await CreateWebhook();

        Assert.StartsWith("whsec_", SecretOf(created));
        Assert.Matches("^[0-9a-f-]{36}$", UuidOf(created));
        Assert.True(created.GetProperty("webhook").GetProperty("enabled").GetBoolean());
        Assert.Equal(["deploy.start", "notify.me"], created.GetProperty("webhook").GetProperty("events").EnumerateArray().Select(type => type.GetString()));

        var listed = (await Get("/api/webhooks")).AssertOk().Json();
        Assert.Equal(1, listed.GetArrayLength());
        Assert.False(listed[0].TryGetProperty("secret", out _));
        Assert.NotEqual(SecretOf(created), Webhook.Select().First()!.Secret);
        Assert.Equal("""{"name":"CI","secured":true}""", History.Select().Where("type", "webhook.created").First()!.Details);
    }

    [Fact]
    public async Task InvalidWebhooksAreRefused()
    {
        await LoginAs();

        object[] bodies =
        [
            new { name = "", events = new[] { "a.b" } },
            new { name = "CI", events = Array.Empty<string>() },
            new { name = "CI", events = new[] { "Not Valid" } },
            new { name = "CI", events = new[] { "a.*" } },
            new { name = "CI", events = Enumerable.Range(1, 21).Select(i => $"e.{i}").ToArray() },
        ];
        foreach (var body in bodies)
            (await PostJson("/api/webhooks", body)).AssertUnprocessableContent();
    }

    [Fact]
    public async Task ACallWithTheSecretTriggersEachEvent()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        var created = await CreateWebhook();
        (await Post("/api/auth/logout")).AssertNoContent();

        (await Call(UuidOf(created), """{"ref":"main"}""", Secret(SecretOf(created)))).AssertNoContent();

        Assert.Equal(["user.logged_in", "deploy.start", "notify.me"], announced.Types);
        Assert.Equal("main", announced.PayloadOf(1).GetProperty("ref").GetString());

        var line = History.Select().Where("type", "event.triggered").Order("id", "ASC").First()!;
        Assert.Equal(HistoryService.OriginWebhook, line.Origin);
        Assert.Equal("""{"event":"deploy.start","payload":{"ref":"main"},"webhook":"CI"}""", line.Details);

        var call = WebhookCall.Select().Where("webhook", IdOf(created)).First()!;
        Assert.Equal(WebhookService.CallAccepted, call.Status);
        Assert.Equal("""{"ref":"main"}""", call.Payload);
        Assert.NotNull(Webhook.Select().First()!.LastCalledAt);
    }

    [Fact]
    public async Task ACallWithASignatureIsAccepted()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        var created = await CreateWebhook("push");
        var body = """{"push":{}}""";

        (await Call(UuidOf(created), body, new() { ["X-Hub-Signature-256"] = Signature(body, SecretOf(created)) })).AssertNoContent();
        (await Call(UuidOf(created), body, new() { ["X-Hub-Signature"] = Signature(body, SecretOf(created)).ToUpperInvariant().Replace("SHA256=", "sha256=") })).AssertNoContent();
        (await Call(UuidOf(created), "", Secret(SecretOf(created)))).AssertNoContent();

        Assert.Equal(["push", "push", "push"], announced.Types.Skip(1));
        Assert.Equal("""{"push":{}}""", WebhookCall.Select().Order("id", "ASC").First()!.Payload);
        Assert.Equal(JsonValueKind.Object, announced.PayloadOf(2).GetProperty("push").ValueKind);
        Assert.Empty(announced.LastPayload.EnumerateObject());
    }

    [Fact]
    public async Task RefusedCallsAreTracedButTriggerNothing()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        var created = await CreateWebhook();
        var uuid = UuidOf(created);
        var secret = Secret(SecretOf(created));

        (await Call(uuid, "{}")).AssertUnauthorized().AssertJson(new { error = "Invalid secret or signature" });
        (await Call(uuid, "{}", Secret("wrong"))).AssertUnauthorized();
        (await Call(uuid, "{}", new() { ["X-Hub-Signature-256"] = Signature("""{"other":1}""", SecretOf(created)) })).AssertUnauthorized();
        (await Call(uuid, "[1]", secret)).AssertUnprocessableContent();
        (await Call(uuid, $$"""{"a":"{{new string('x', 40000)}}"}""", secret)).AssertUnprocessableContent();
        (await Call("00000000-0000-4000-8000-000000000000", "{}", secret)).AssertNotFound().AssertJson(new { error = "Webhook not found" });

        (await PutJson($"/api/webhooks/{IdOf(created)}", new { name = "CI", events = new[] { "deploy.start" }, enabled = false })).AssertOk();
        (await Call(uuid, "{}", secret)).AssertForbidden().AssertJson(new { error = "Webhook disabled" });

        Assert.Equal(["user.logged_in"], announced.Types);

        var calls = (await Get($"/api/webhooks/{IdOf(created)}/calls")).AssertOk().Json();
        Assert.Equal(["disabled", "invalid", "invalid", "unauthorized", "unauthorized", "unauthorized"], Statuses(calls));
        Assert.Equal(WebhookService.MaxPayloadBytes, Encoding.UTF8.GetByteCount(calls[1].GetProperty("payload").GetString()!));
        // The body of an unauthenticated call is not kept
        Assert.Equal(JsonValueKind.Null, calls[3].GetProperty("payload").ValueKind);
        Assert.NotNull(History.Select().Where("type", "webhook.disabled").First());
    }

    [Fact]
    public async Task RefusedCallsAreListedForTheWorkspace()
    {
        var signals = await SentSignals.Listen();
        await LoginAs();
        var created = await CreateWebhook();
        var uuid = UuidOf(created);

        (await Call(uuid, "{}", Secret(SecretOf(created)))).AssertNoContent();
        Assert.Empty(signals.OfType(WorkspaceSignals.WebhookRefused));

        var triggered = signals.OfType(WorkspaceSignals.HistoryCreated)
            .Where(signal => signal.GetProperty("history_type").GetString() == "event.triggered")
            .Select(signal => (signal.GetProperty("origin").GetString(), signal.GetProperty("event").GetString(), signal.GetProperty("source").GetInt64()));
        Assert.Equal([("webhook", "deploy.start", IdOf(created)), ("webhook", "notify.me", IdOf(created))], triggered);

        (await Call(uuid, "{}")).AssertUnauthorized();
        (await Call(uuid, "[1]", Secret(SecretOf(created)))).AssertUnprocessableContent();

        var refused = (await Get("/api/webhooks/refused-calls")).AssertOk().Json();
        Assert.Equal(["invalid", "unauthorized"], Statuses(refused));
        Assert.Equal("CI", refused[0].GetProperty("webhook_name").GetString());
        Assert.Equal([IdOf(created), IdOf(created)], signals.OfType(WorkspaceSignals.WebhookRefused).Select(signal => signal.GetProperty("webhook").GetInt64()));

        (await Post("/api/auth/logout")).AssertNoContent();
        await LoginAs("grace@tower.test");
        Assert.Equal(0, (await Get("/api/webhooks/refused-calls")).AssertOk().Json().GetArrayLength());
    }

    [Fact]
    public async Task AnUnsecuredWebhookNeedsNoSecret()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        var created = (await PostJson("/api/webhooks", new { name = "Test", events = new[] { "ping" }, secured = false })).AssertCreated().Json();
        var id = IdOf(created);

        Assert.Equal(JsonValueKind.Null, created.GetProperty("secret").ValueKind);
        Assert.False(created.GetProperty("webhook").GetProperty("secured").GetBoolean());
        Assert.True((await CreateWebhook()).GetProperty("webhook").GetProperty("secured").GetBoolean());

        (await Call(UuidOf(created), """{"hello":"world"}""")).AssertNoContent();
        (await Call(UuidOf(created), "[1]")).AssertUnprocessableContent();
        Assert.Equal(["user.logged_in", "ping"], announced.Types);

        // No secret to regenerate, and the choice cannot change
        (await Post($"/api/webhooks/{id}/secret")).AssertConflict().AssertJson(new { error = "Unsecured webhook" });
        var updated = (await PutJson($"/api/webhooks/{id}", new { name = "Test", events = new[] { "ping" }, enabled = true, secured = true })).AssertOk().Json();
        Assert.False(updated.GetProperty("secured").GetBoolean());

        // An unsecured call is authenticated by its address: its body is kept
        var calls = (await Get($"/api/webhooks/{id}/calls")).AssertOk().Json();
        Assert.Equal(["invalid", "accepted"], Statuses(calls));
        Assert.Equal("""{"hello":"world"}""", calls[1].GetProperty("payload").GetString());
    }

    [Fact]
    public async Task TheUpdateAndTheSecretRegeneration()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        var created = await CreateWebhook();
        var id = IdOf(created);

        var updated = (await PutJson($"/api/webhooks/{id}", new { name = "Deploy", events = new[] { "deploy.end", "deploy.end" }, enabled = true })).AssertOk().Json();
        Assert.Equal("Deploy", updated.GetProperty("name").GetString());
        Assert.Equal(["deploy.end"], updated.GetProperty("events").EnumerateArray().Select(type => type.GetString()));
        Assert.Null(History.Select().Where("type", "webhook.enabled").First());

        var secret = (await Post($"/api/webhooks/{id}/secret")).AssertOk().Json().GetProperty("secret").GetString()!;
        Assert.NotEqual(SecretOf(created), secret);
        Assert.NotNull(History.Select().Where("type", "webhook.secret_regenerated").First());

        (await Call(UuidOf(created), "{}", Secret(SecretOf(created)))).AssertUnauthorized();
        (await Call(UuidOf(created).ToUpperInvariant(), "{}", Secret(secret))).AssertNoContent();
        Assert.Equal(["user.logged_in", "deploy.end"], announced.Types);
    }

    [Fact]
    public async Task TheDeletionRemovesTheWebhookAndItsCalls()
    {
        await LoginAs();
        var created = await CreateWebhook();
        (await Call(UuidOf(created), "{}", Secret(SecretOf(created)))).AssertNoContent();

        (await Delete($"/api/webhooks/{IdOf(created)}")).AssertNoContent();

        Assert.Equal(0, (await Get("/api/webhooks")).AssertOk().Json().GetArrayLength());
        Assert.Null(WebhookCall.Select().Where("webhook", IdOf(created)).First());
        (await Call(UuidOf(created), "{}", Secret(SecretOf(created)))).AssertNotFound();
        // What it triggered stays in the history
        Assert.NotNull(History.Select().Where("type", "event.triggered").First());
        Assert.NotNull(History.Select().Where("type", "webhook.deleted").First());
    }

    [Fact]
    public async Task WebhooksStayInTheirWorkspace()
    {
        await LoginAs();
        var id = IdOf(await CreateWebhook());
        (await Post("/api/auth/logout")).AssertNoContent();
        await LoginAs("grace@tower.test");

        Assert.Equal(0, (await Get("/api/webhooks")).AssertOk().Json().GetArrayLength());
        (await PutJson($"/api/webhooks/{id}", new { name = "X", events = new[] { "a.b" }, enabled = false })).AssertNotFound();
        (await Post($"/api/webhooks/{id}/secret")).AssertNotFound();
        (await Get($"/api/webhooks/{id}/calls")).AssertNotFound();
        (await Delete($"/api/webhooks/{id}")).AssertNotFound();
    }

    [Fact]
    public async Task TheWebhookOfABeaconStopsWithItAndIsThrottled()
    {
        var signals = await SentSignals.Listen();
        var user = await LoginAs();
        var workspace = WorkspaceOf(user);
        var opened = await Inject<HistoryService>().Log(workspace.Id, "beacon.opened", new Dictionary<string, object?>(), user: user.Id);
        var beacon = await new Beacon
        {
            Workspace = workspace.Id,
            Name = "Probe",
            History = opened.Id,
            CreatedBy = user.Id,
            ExpiresAt = DateTime.UtcNow.AddHours(1),
            CreatedAt = DateTime.UtcNow,
        }.SaveAsync();
        var (webhook, secret) = await Inject<WebhookService>().Create(workspace.Id, "Probe", ["probe.hit"], beacon: beacon.Id);

        for (var i = 0; i < WebhookRateLimiter.MaxCalls; i++)
            (await Call(webhook.Uuid, "{}", Secret(secret!))).AssertNoContent();
        (await Call(webhook.Uuid, "{}", Secret(secret!))).AssertStatus(StatusCode.TooManyRequests);

        Assert.All(History.Select().Where("type", "event.triggered").Fetch(), line => Assert.Equal(opened.Id, line.Parent));
        Assert.Equal(0, (await Get("/api/webhooks")).AssertOk().Json().GetArrayLength());

        beacon.ExpiredAt = DateTime.UtcNow;
        await beacon.SaveAsync();
        (await Call(webhook.Uuid, "{}", Secret(secret!))).AssertStatus(StatusCode.Gone).AssertJson(new { error = "Beacon expired" });

        Assert.Empty(signals.OfType(WorkspaceSignals.WebhookRefused));
        Assert.Equal(0, (await Get("/api/webhooks/refused-calls")).AssertOk().Json().GetArrayLength());
    }

    [Fact]
    public async Task TheWebhookEventsAreSuggested()
    {
        await LoginAs();
        await CreateWebhook("deploy.start", "deploy.start");

        var suggestions = (await Get("/api/events/suggestions")).AssertOk().Json().EnumerateArray()
            .ToDictionary(suggestion => suggestion.GetProperty("source").GetString()!, suggestion => suggestion.GetProperty("types").EnumerateArray().Select(type => type.GetString()).ToList());
        Assert.Equal(["deploy.start"], suggestions["webhook"]);
    }
}
