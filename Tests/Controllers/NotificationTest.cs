using System.Text.Json;
using App.Configuration;
using App.Domain.Notifications;
using App.Infrastructure.Push;
using App.Models;
using App.Queues;
using Cube.Core;
using Cube.Env.Configuration;
using Cube.Testing;
using Cube.Web.Http;
using Tests.Support;

namespace Tests.Controllers;

public sealed class NotificationTest : TowerTestCase
{
    const string P256dh = "BNcRdreALRFXTkOOUHK1EtK2wtaz5Ry4YfYCA_0QTpQtUbVlUls0VJXg7A8u-Ts1XbjhazAkj7I99e8QcYP7DkM";

    static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    readonly RecordingPushSender sender = new();


    public NotificationTest()
    {
        Scope.Current.Provide<PushSender>(sender);
        ConfigurePush(enabled: true);
    }


    // The configuration is shared by the tests: each one gets its own copy
    static void ConfigurePush(bool enabled) =>
        Scope.Current.Provide(
            Configuration.FromSource(new TowerConfiguration())
                .Add(
                    enabled
                        ? new PushConfiguration("public-key", "private-key", "mailto:admin@example.com")
                        : new PushConfiguration()));


    async Task<JsonElement> Subscribe(string endpoint = "https://fcm.googleapis.com/fcm/send/abc") =>
        (await PutJson(
            "/api/push/subscriptions",
            new
            {
                endpoint,
                keys = new
                {
                    p256dh = P256dh,
                    auth = "tBHItJI5svbpez7KI4CCXg",
                },
                content_encoding = "aes128gcm",
            })).AssertOk()
        .Json();


    Task<ResponseAssert> PutSubscription(string endpoint, string contentEncoding = "aes128gcm") =>
        PutJson(
            "/api/push/subscriptions",
            new
            {
                endpoint,
                keys = new
                {
                    p256dh = "abc",
                    auth = "abc",
                },
                content_encoding = contentEncoding,
            });


    // An event received, then a notification to the author of the flow
    async Task<JsonElement> CreateNotifyingFlow(
        string pattern = "*",
        string title = "{workspace} · {event}",
        string message = "",
        string url = "") =>
        (await PostJson(
            "/api/flows",
            new
            {
                name = "Notify",
                graph = JsonSerializer.Serialize(
                    new
                    {
                        nodes = new object[]
                        {
                            new
                            {
                                id = "start",
                                type = "event.received",
                                position = new
                                {
                                    x = 0,
                                    y = 0,
                                },
                                inputs = new { pattern },
                            },
                            new
                            {
                                id = "notify",
                                type = "action.notify",
                                position = new
                                {
                                    x = 0,
                                    y = 0,
                                },
                                inputs = new
                                {
                                    title,
                                    message,
                                    url,
                                },
                            },
                        },
                        edges = new object[]
                        {
                            new
                            {
                                source = "start",
                                source_pin = "then",
                                target = "notify",
                                target_pin = "exec",
                            },
                        },
                    }),
            })).AssertCreated()
        .Json();


    async Task Trigger(string type, object? payload = null) =>
        (await PostJson(
            "/api/events",
            new
            {
                type,
                payload = JsonSerializer.Serialize(payload ?? new { }),
            })).AssertNoContent();


    static async Task ProcessQueue()
    {
        var queue = Inject<FlowQueue>();
        while (await queue.ProcessNext())
        {
        }
    }


    async Task LogOut() => (await Post("/api/auth/logout")).AssertNoContent();


    static long IdOf(JsonElement element) => element.GetProperty("id").GetInt64();


    [Fact]
    public async Task RoutesRequireAuthentication()
    {
        (await Get("/api/push")).AssertUnauthorized();
        (await Get("/api/push/subscriptions")).AssertUnauthorized();
        (await PostJson("/api/push/subscriptions/claim", new { endpoint = "https://fcm.googleapis.com/fcm/send/abc" }))
            .AssertUnauthorized();
    }


    [Fact]
    public async Task TheConfigurationGivesThePublicKeyOnlyWhenSetUp()
    {
        await LoginAs();
        var configuration = (await Get("/api/push")).AssertOk().Json();
        Assert.True(configuration.GetProperty("enabled").GetBoolean());
        Assert.Equal("public-key", configuration.GetProperty("public_key").GetString());

        ConfigurePush(enabled: false);
        configuration = (await Get("/api/push")).AssertOk().Json();
        Assert.False(configuration.GetProperty("enabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, configuration.GetProperty("public_key").ValueKind);
        (await PutSubscription("https://fcm.googleapis.com/fcm/send/abc")).AssertConflict();
    }


    [Fact]
    public async Task ASubscriptionIsUpdatedRatherThanDuplicated()
    {
        await LoginAs();
        var first = await Subscribe();
        var again = await Subscribe();
        Assert.Equal(IdOf(first), IdOf(again));
        Assert.Equal("https://fcm.googleapis.com/fcm/send/abc", again.GetProperty("endpoint").GetString());
        Assert.Equal(1, (await Get("/api/push/subscriptions")).Json().GetArrayLength());

        (await PutSubscription("http://push.example.com/abc")).AssertUnprocessableContent();
        (await PutSubscription("https://fcm.googleapis.com/fcm/send/abc", "gzip")).AssertUnprocessableContent();
        // Anything but a browser push service would make Tower post where the user tells it to
        foreach (var endpoint in new[]
                 {
                     "https://10.0.0.5:8443/x", "https://127.0.0.1/x", "https://fcm.googleapis.com.evil.com/x",
                     "https://fcm.googleapis.com:8443/x", "https://evilpush.apple.com/x",
                 })
            (await PutSubscription(endpoint)).AssertUnprocessableContent();
        (await PutSubscription("https://web.push.apple.com/abc")).AssertOk();
    }


    [Fact]
    public async Task ASubscriptionBelongsToTheLastUserOfTheBrowser()
    {
        await LoginAs("bob@tower.test");
        await Subscribe();
        await LogOut();

        await LoginAs("alice@tower.test");
        await Subscribe();
        Assert.Equal(1, (await Get("/api/push/subscriptions")).Json().GetArrayLength());
        await LogOut();

        await LoginAs("bob@tower.test");
        Assert.Equal(0, (await Get("/api/push/subscriptions")).Json().GetArrayLength());
    }


    [Fact]
    public async Task TheSubscriptionsOfSomeoneElseCannotBeTouched()
    {
        await LoginAs("bob@tower.test");
        var bobs = IdOf(await Subscribe("https://fcm.googleapis.com/fcm/send/bob"));
        await LogOut();

        await LoginAs("alice@tower.test");
        Assert.Equal(0, (await Get("/api/push/subscriptions")).Json().GetArrayLength());
        (await Delete($"/api/push/subscriptions/{bobs}")).AssertNotFound();
        (await PostJson(
            $"/api/push/subscriptions/{bobs}/test",
            new
            {
                title = "Tower",
                body = "Test",
            })).AssertNotFound();
        Assert.NotNull(await PushSubscription.FindAsync(bobs));
    }


    [Fact]
    public async Task ABrowserIsEnabledPerWorkspace()
    {
        var alice = await LoginAs();
        var pro = WorkspaceOf(alice);
        var perso = IdOf((await PostJson("/api/workspaces", new { name = "Perso" })).AssertCreated().Json());
        await Subscribe("https://fcm.googleapis.com/fcm/send/laptop");
        await CreateNotifyingFlow();

        (await PutJson("/api/workspaces/current", new { workspace = perso })).AssertOk();
        Assert.Equal(0, (await Get("/api/push/subscriptions")).Json().GetArrayLength());
        await Subscribe("https://fcm.googleapis.com/fcm/send/phone");
        await CreateNotifyingFlow();
        await Trigger("perso.event");

        (await PutJson("/api/workspaces/current", new { workspace = pro.Id })).AssertOk();
        await Trigger("pro.event");
        await ProcessQueue();

        Assert.Equal(
            [
                ("https://fcm.googleapis.com/fcm/send/phone", "Perso · perso.event"),
                ("https://fcm.googleapis.com/fcm/send/laptop", $"{pro.Name} · pro.event")
            ],
            sender.Sent.Select(sent => (sent.Endpoint, sent.Message["title"] as string)));
    }


    [Fact]
    public async Task TheSameBrowserCanBeEnabledInSeveralWorkspaces()
    {
        await LoginAs();
        var first = IdOf(await Subscribe());
        var perso = IdOf((await PostJson("/api/workspaces", new { name = "Perso" })).AssertCreated().Json());
        (await PutJson("/api/workspaces/current", new { workspace = perso })).AssertOk();
        var second = IdOf(await Subscribe());

        Assert.NotEqual(first, second);
        (await Delete($"/api/push/subscriptions/{first}")).AssertNotFound();
        (await Delete($"/api/push/subscriptions/{second}")).AssertNoContent();
        Assert.NotNull(await PushSubscription.FindAsync(first));
    }


    [Fact]
    public async Task AClaimDropsWhatAnotherUserEnabledOnTheBrowser()
    {
        await LoginAs("bob@tower.test");
        var bobs = IdOf(await Subscribe());
        await LogOut();

        await LoginAs("alice@tower.test");
        (await PostJson(
            "/api/push/subscriptions/claim",
            new { endpoint = "https://fcm.googleapis.com/fcm/send/other" })).AssertNoContent();
        Assert.NotNull(await PushSubscription.FindAsync(bobs));
        (await PostJson("/api/push/subscriptions/claim", new { endpoint = "https://fcm.googleapis.com/fcm/send/abc" }))
            .AssertNoContent();
        Assert.Null(await PushSubscription.FindAsync(bobs));
        (await PostJson("/api/push/subscriptions/claim", new { endpoint = "http://push.example.com/abc" }))
            .AssertUnprocessableContent();
    }


    [Fact]
    public async Task ATestNotificationIsSentThenTheSubscriptionDeleted()
    {
        await LoginAs();
        var subscription = IdOf(await Subscribe());

        (await PostJson(
            $"/api/push/subscriptions/{subscription}/test",
            new
            {
                title = "Tower",
                body = "It works",
            })).AssertNoContent();
        Assert.Equal("It works", sender.Sent[0].Message["body"]);
        Assert.NotEqual(
            JsonValueKind.Null,
            (await Get("/api/push/subscriptions")).Json()[0].GetProperty("last_success_at").ValueKind);

        (await Delete($"/api/push/subscriptions/{subscription}")).AssertNoContent();
        Assert.Equal(0, (await Get("/api/push/subscriptions")).Json().GetArrayLength());
    }


    [Fact]
    public async Task ANotificationShowsTheUploadedIconOfItsWorkspace()
    {
        var workspace = WorkspaceOf(await LoginAs());
        var subscription = IdOf(await Subscribe());
        (await PostJson(
            $"/api/push/subscriptions/{subscription}/test",
            new
            {
                title = "Tower",
                body = "Without icon",
            })).AssertNoContent();
        Assert.False(sender.Sent[0].Message.ContainsKey("icon"));

        (await Send(new Request("PUT", $"/api/workspaces/{workspace.Id}/icon", rawBody: Png, cookies: Cookies)))
            .AssertOk();
        var path = $"/api/workspace-icons/{(await Workspace.FindAsync(workspace.Id))!.Icon}";
        (await PostJson(
            $"/api/push/subscriptions/{subscription}/test",
            new
            {
                title = "Tower",
                body = "With icon",
            })).AssertNoContent();
        Assert.Equal(path, sender.Sent[1].Message["icon"]);

        await CreateNotifyingFlow();
        await Trigger("pr.opened");
        await ProcessQueue();
        Assert.Equal(path, sender.Sent[^1].Message["icon"]);
    }


    [Fact]
    public async Task ATestToAGoneSubscriptionDeletesIt()
    {
        await LoginAs();
        var subscription = IdOf(await Subscribe());
        sender.Statuses.Enqueue(410);

        (await PostJson(
            $"/api/push/subscriptions/{subscription}/test",
            new
            {
                title = "Tower",
                body = "",
            })).AssertStatus(502);
        Assert.Null(await PushSubscription.FindAsync(subscription));
    }


    [Fact]
    public async Task AMatchingEventIsSentToEveryBrowserOfTheUser()
    {
        var workspace = WorkspaceOf(await LoginAs()).Id;
        await Subscribe("https://fcm.googleapis.com/fcm/send/phone");
        await Subscribe("https://fcm.googleapis.com/fcm/send/laptop");
        var flow = IdOf(await CreateNotifyingFlow("deploy.*", "Deployed", "{payload.env}"));

        await Trigger("deploy.done", new { env = "prod" });
        await Trigger("task.reminder", new { title = "Ignored" });
        await ProcessQueue();

        Assert.Equal(
            ["https://fcm.googleapis.com/fcm/send/phone", "https://fcm.googleapis.com/fcm/send/laptop"],
            sender.Sent.Select(sent => sent.Endpoint));
        var message = sender.Sent[0].Message;
        Assert.Equal("Deployed", message["title"]);
        Assert.Equal("prod", message["body"]);
        Assert.Equal($"flow-{flow}-notify", message["tag"]);
        Assert.Matches($@"^/history\?workspace={workspace}&line=\d+$", (string)message["url"]!);
    }


    [Fact]
    public async Task ANotificationOpensTheAddressItIsGiven()
    {
        await LoginAs();
        await Subscribe();
        var flow = IdOf(await CreateNotifyingFlow("pr.*", url: "{payload.link}"));

        await Trigger("pr.opened", new { link = "https://bitbucket.org/team/api/pull-requests/42" });
        await Trigger("pr.updated", new { link = "javascript:alert(1)" });
        await ProcessQueue();

        Assert.Equal(
            "https://bitbucket.org/team/api/pull-requests/42",
            (string)Assert.Single(sender.Sent).Message["url"]!);
        Assert.Equal(
            "failed",
            (await Get($"/api/flows/{flow}/runs")).AssertOk()
            .Json()[0]
            .GetProperty("status")
            .GetString());
    }


    [Fact]
    public async Task AGoneSubscriptionIsDeleted()
    {
        await LoginAs();
        var subscription = IdOf(await Subscribe());
        await CreateNotifyingFlow();
        sender.Statuses.Enqueue(410);

        await Trigger("deploy.done");
        await ProcessQueue();

        Assert.Null(await PushSubscription.FindAsync(subscription));
    }


    [Fact]
    public async Task AThrottledNotificationIsRetried()
    {
        await LoginAs();
        var subscription = IdOf(await Subscribe());
        await CreateNotifyingFlow();
        sender.Statuses.Enqueue(429);
        sender.Statuses.Enqueue(503);

        await Trigger("deploy.done");
        await ProcessQueue();

        Assert.Equal(3, sender.Sent.Count);
        Assert.Equal([2, 4], sender.Waits);
        Assert.NotNull((await PushSubscription.FindAsync(subscription))!.LastSuccessAt);
    }


    [Fact]
    public async Task TheRetriesStop()
    {
        await LoginAs();
        var subscription = IdOf(await Subscribe());
        await CreateNotifyingFlow();
        foreach (var status in new[] { 500, 500, 500, 500 })
            sender.Statuses.Enqueue(status);

        await Trigger("deploy.done");
        await ProcessQueue();

        Assert.Equal(PushService.MaxAttempts, sender.Sent.Count);
        Assert.NotNull(await PushSubscription.FindAsync(subscription));
    }


    [Fact]
    public async Task AFormerMemberIsNoLongerNotified()
    {
        var bob = await LoginAs("bob@tower.test");
        await LogOut();
        var alice = await LoginAs("alice@tower.test");
        var aliceWorkspace = WorkspaceOf(alice).Id;
        (await PostJson($"/api/workspaces/{aliceWorkspace}/members", new { email = bob.Email })).AssertOk();
        await LogOut();

        await LoginAs("bob@tower.test");
        (await PutJson("/api/workspaces/current", new { workspace = aliceWorkspace })).AssertOk();
        await Subscribe();
        await CreateNotifyingFlow();
        await LogOut();

        await LoginAs("alice@tower.test");
        (await Delete($"/api/workspaces/{aliceWorkspace}/members/{bob.Id}")).AssertNoContent();
        Assert.Equal(
            0,
            await PushSubscription.Select()
                .Where("user", bob.Id)
                .CountAsync());

        await Trigger("deploy.done");
        await ProcessQueue();
        Assert.Empty(sender.Sent);
    }
}
