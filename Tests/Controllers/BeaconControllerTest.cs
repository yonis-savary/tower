using System.Text.Json;
using App.Domain.Beacons;
using App.Domain.Histories;
using App.Domain.Webhooks;
using App.Models;
using Cube.Testing;
using Cube.Web.Http;
using Tests.Support;

namespace Tests.Controllers;

public sealed class BeaconControllerTest : TowerTestCase
{
    static readonly object[] Probe = [new { name = "Probe", events = new[] { "probe.hit" } }];

    async Task<JsonElement> CreateBeacon(string name = "Laravel probe", int hours = 2) =>
        (await PostJson("/api/beacons", new { name, hours, webhooks = Probe })).AssertCreated().Json();

    Task<ResponseAssert> Call(JsonElement created, string body = """{"route":"/invoices"}""")
    {
        var webhook = created.GetProperty("webhooks")[0];
        return Send(new Request("POST", webhook.GetProperty("path").GetString()!, headers: new Dictionary<string, string>
        {
            ["Content-Type"] = "application/json",
            [WebhookService.HeaderSecret] = webhook.GetProperty("secret").GetString()!,
        }, body: body));
    }

    static long IdOf(JsonElement created) => created.GetProperty("beacon").GetProperty("id").GetInt64();

    static long HistoryOf(JsonElement created) => created.GetProperty("beacon").GetProperty("history").GetInt64();

    static List<string?> TypesOf(JsonElement lines) => [.. lines.EnumerateArray().Select(line => line.GetProperty("type").GetString())];

    [Fact]
    public async Task TheRoutesRequireAuthentication()
    {
        (await Get("/api/beacons")).AssertUnauthorized();
        (await PostJson("/api/beacons", new { name = "Probe", hours = 1, webhooks = Probe })).AssertUnauthorized();
        (await PostJson("/api/beacons/1/expire")).AssertUnauthorized();
    }

    [Fact]
    public async Task TheCreationGivesTheSecretsAndStaysOutOfTheWorkspaceScreens()
    {
        await LoginAs();

        var created = await CreateBeacon();

        Assert.Equal("Laravel probe", created.GetProperty("beacon").GetProperty("name").GetString());
        Assert.True(created.GetProperty("beacon").GetProperty("active").GetBoolean());
        Assert.StartsWith("/api/hooks/", created.GetProperty("webhooks")[0].GetProperty("path").GetString());
        Assert.StartsWith("whsec_", created.GetProperty("webhooks")[0].GetProperty("secret").GetString());
        Assert.StartsWith("twr_", created.GetProperty("config").GetProperty("client_id").GetString());
        Assert.False(created.GetProperty("config").TryGetProperty("handlers", out _));
        Assert.Equal(["probe.hit"], created.GetProperty("beacon").GetProperty("webhooks")[0].GetProperty("events").EnumerateArray().Select(type => type.GetString()));

        Assert.Equal(0, (await Get("/api/webhooks")).AssertOk().Json().GetArrayLength());
        Assert.Equal(0, (await Get("/api/access-keys")).AssertOk().Json().GetArrayLength());
        var webhook = (await Webhook.FindWhereAsync(new Dictionary<string, object?> { ["beacon"] = IdOf(created) }))!;
        (await PutJson($"/api/webhooks/{webhook.Id}", new { name = "Taken", events = new[] { "a.b" }, enabled = true })).AssertNotFound();
        var key = (await AccessKey.FindWhereAsync(new Dictionary<string, object?> { ["beacon"] = IdOf(created) }))!;
        (await Delete($"/api/access-keys/{key.Id}")).AssertNotFound();
        Assert.Equal("Beacon Laravel probe", key.Name);
    }

    [Fact]
    public async Task InvalidBeaconsAreRefused()
    {
        await LoginAs();

        object[] bodies =
        [
            new { name = "Probe", hours = 0, webhooks = Probe },
            new { name = "Probe", hours = 169, webhooks = Probe },
            new { name = "Probe", hours = 1, webhooks = Array.Empty<object>() },
            new { name = "Probe", hours = 1, webhooks = Enumerable.Repeat(Probe[0], 6) },
            new { name = "Probe", hours = 1, webhooks = new[] { new { name = "Probe", events = new[] { "Not A Type" } } } },
            new { name = "", hours = 1, webhooks = Probe },
        ];
        foreach (var body in bodies)
            (await PostJson("/api/beacons", body)).AssertUnprocessableContent();
    }

    [Fact]
    public async Task ABeaconOpensToTheWorkspaceEachWayOnItsOwn()
    {
        await LoginAs();

        var closed = await CreateBeacon();
        Assert.Equal(JsonValueKind.Null, closed.GetProperty("beacon").GetProperty("receive_workspace").ValueKind);
        Assert.False(closed.GetProperty("beacon").GetProperty("emit_to_workspace").GetBoolean());

        (await PostJson("/api/beacons", new { name = "Probe", hours = 1, webhooks = Probe, receive_workspace = Array.Empty<string>() })).AssertUnprocessableContent();
        (await PostJson("/api/beacons", new { name = "Probe", hours = 1, webhooks = Probe, receive_workspace = new[] { "Not A Pattern" } })).AssertUnprocessableContent();

        var open = (await PostJson("/api/beacons", new { name = "Open", hours = 1, webhooks = Probe, receive_workspace = new[] { "test.b", "test.b", "pr.*" }, emit_to_workspace = true })).AssertCreated().Json();
        Assert.Equal(["test.b", "pr.*"], open.GetProperty("beacon").GetProperty("receive_workspace").EnumerateArray().Select(pattern => pattern.GetString()));
        Assert.True(open.GetProperty("beacon").GetProperty("emit_to_workspace").GetBoolean());
        Assert.Equal(
            open.GetProperty("beacon").GetProperty("receive_workspace").GetRawText(),
            (await Get("/api/beacons")).AssertOk().Json()[0].GetProperty("receive_workspace").GetRawText());

        var details = JsonDocument.Parse((await History.FindAsync(HistoryOf(open)))!.Details!).RootElement;
        Assert.Equal(["test.b", "pr.*"], details.GetProperty("receive_workspace").EnumerateArray().Select(pattern => pattern.GetString()));
        Assert.True(details.GetProperty("emit_to_workspace").GetBoolean());
    }

    [Fact]
    public async Task TheCallsAreListedUnderTheBeaconLine()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        var created = await CreateBeacon();

        (await Call(created)).AssertNoContent();

        var lines = (await Get("/api/history")).AssertOk().Json();
        Assert.Equal(["beacon.created", "user.logged_in"], TypesOf(lines));
        Assert.Equal(1, lines[0].GetProperty("children").GetInt64());
        Assert.Equal(HistoryOf(created), lines[0].GetProperty("id").GetInt64());

        var children = (await Get("/api/history", new Dictionary<string, object?> { ["parent"] = HistoryOf(created) })).AssertOk().Json();
        Assert.Equal(["event.triggered"], TypesOf(children));
        Assert.Equal(HistoryOf(created), children[0].GetProperty("parent").GetInt64());

        // The login line is announced too
        Assert.Equal("probe.hit", announced.Types[^1]);
        Assert.Equal("/invoices", announced.LastPayload.GetProperty("route").GetString());

        Assert.Equal(0, (await Get("/api/history/events")).AssertOk().Json().GetArrayLength());
        Assert.Equal(1, (await Get("/api/beacons")).AssertOk().Json()[0].GetProperty("events").GetInt64());
    }

    [Fact]
    public async Task AWorkspaceHasFiveActiveBeaconsAtMost()
    {
        await LoginAs();
        var created = new List<JsonElement>();
        for (var index = 1; index <= BeaconService.MaxActive; index++)
            created.Add(await CreateBeacon($"Probe {index}"));

        (await PostJson("/api/beacons", new { name = "One more", hours = 1, webhooks = Probe })).AssertConflict();

        (await PostJson($"/api/beacons/{IdOf(created[0])}/expire")).AssertOk();
        await CreateBeacon("One more");
    }

    [Fact]
    public async Task ExpiringRevokesTheConfigurationAndRefusesTheCalls()
    {
        var signals = await DeviceSignals.Listen();
        await LoginAs();
        var created = await CreateBeacon();

        var expired = (await PostJson($"/api/beacons/{IdOf(created)}/expire")).AssertOk().Json();
        Assert.False(expired.GetProperty("active").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, expired.GetProperty("expired_at").ValueKind);
        (await PostJson($"/api/beacons/{IdOf(created)}/expire")).AssertConflict();
        (await PostJson("/api/beacons/999/expire")).AssertNotFound();

        (await Call(created)).AssertStatus(StatusCode.Gone);
        var key = (await AccessKey.FindWhereAsync(new Dictionary<string, object?> { ["beacon"] = IdOf(created) }))!;
        Assert.NotNull(key.RevokedAt);
        var order = signals.OfType("disconnect").Single();
        Assert.Equal(key.Id, order.GetProperty("access_key").GetInt64());
        Assert.Equal("revoked", order.GetProperty("reason").GetString());

        var children = (await Get("/api/history", new Dictionary<string, object?> { ["parent"] = HistoryOf(created) })).AssertOk().Json();
        Assert.Equal(["beacon.expired"], TypesOf(children));
        Assert.True(JsonDocument.Parse(children[0].GetProperty("details").GetString()!).RootElement.GetProperty("manual").GetBoolean());
    }

    [Fact]
    public async Task BeaconsExpireAtTheirTime()
    {
        await LoginAs();
        var created = await CreateBeacon();
        Beacon.Update().Set("expires_at", DateTime.UtcNow.AddMinutes(-1)).Where("id", IdOf(created)).Execute();

        // Between its time and the next run of the schedule, the calls are already refused
        (await Call(created)).AssertStatus(StatusCode.Gone);

        await Inject<BeaconService>().ExpireDue();

        Assert.NotNull((await Beacon.FindAsync(IdOf(created)))!.ExpiredAt);
        var line = History.Select().Where("type", "beacon.expired").First()!;
        Assert.False(JsonDocument.Parse(line.Details!).RootElement.GetProperty("manual").GetBoolean());
    }

    [Fact]
    public async Task TheCallsAreThrottled()
    {
        await LoginAs();
        var created = await CreateBeacon();
        for (var call = 0; call < 60; call++)
            (await Call(created)).AssertNoContent();

        (await Call(created)).AssertTooManyRequests();
    }

    [Fact]
    public async Task ThePurgeDeletesOldBeaconsWithTheirLines()
    {
        await LoginAs();
        var old = await CreateBeacon("Old");
        var kept = await CreateBeacon("Kept");
        (await Call(old)).AssertNoContent();
        (await PostJson($"/api/beacons/{IdOf(old)}/expire")).AssertOk();
        Beacon.Update().Set("created_at", DateTime.UtcNow.AddDays(-40)).Where("id", IdOf(old)).Execute();
        History.Update().Set("created_at", DateTime.UtcNow.AddDays(-40)).Where("id", HistoryOf(old)).Execute();

        await Inject<BeaconService>().PurgeExpired(new HistoryConfiguration());

        Assert.Null(await Beacon.FindAsync(IdOf(old)));
        Assert.Null(await History.FindAsync(HistoryOf(old)));
        Assert.Equal(0, History.Select().Where("parent", HistoryOf(old)).Count());
        Assert.Null(await Webhook.FindWhereAsync(new Dictionary<string, object?> { ["beacon"] = IdOf(old) }));
        Assert.Null(await AccessKey.FindWhereAsync(new Dictionary<string, object?> { ["beacon"] = IdOf(old) }));
        Assert.NotNull(await Beacon.FindAsync(IdOf(kept)));
    }

    [Fact]
    public async Task TheHistoryPurgeTakesTheChildrenOfAnExpiredLine()
    {
        await LoginAs();
        var created = await CreateBeacon();
        (await Call(created)).AssertNoContent();
        History.Update().Set("created_at", DateTime.UtcNow.AddDays(-40)).Where("id", HistoryOf(created)).Execute();

        Inject<HistoryService>().PurgeExpired(new HistoryConfiguration());

        Assert.Equal(0, History.Select().Where("workspace", (await Beacon.FindAsync(IdOf(created)))!.Workspace).Where("type", "event.triggered").Count());
        await Inject<BeaconService>().PurgeExpired(new HistoryConfiguration());
    }

    [Fact]
    public async Task BeaconsStayInTheirWorkspace()
    {
        await LoginAs();
        var created = await CreateBeacon();
        (await Post("/api/auth/logout")).AssertNoContent();
        await LoginAs("bob@tower.test");

        Assert.Equal(0, (await Get("/api/beacons")).AssertOk().Json().GetArrayLength());
        (await PostJson($"/api/beacons/{IdOf(created)}/expire")).AssertNotFound();
        Assert.Equal(0, (await Get("/api/history", new Dictionary<string, object?> { ["parent"] = HistoryOf(created) })).AssertOk().Json().GetArrayLength());
    }
}
