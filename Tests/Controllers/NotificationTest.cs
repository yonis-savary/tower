using System.Text.Json;
using App.Configuration;
using App.Domain.Notifications;
using App.Models;
using App.Push;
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

    static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    readonly RecordingPushSender sender = new();

    public NotificationTest()
    {
        Scope.Current.Provide<PushSender>(sender);
        ConfigurePush(enabled: true);
    }

    // The configuration is shared by the tests: each one gets its own copy
    static void ConfigurePush(bool enabled) =>
        Scope.Current.Provide(Configuration.FromSource(new TowerConfiguration())
            .Add(enabled ? new PushConfiguration("public-key", "private-key", "mailto:admin@example.com") : new PushConfiguration()));

    async Task<JsonElement> Subscribe(string endpoint = "https://fcm.googleapis.com/fcm/send/abc") =>
        (await PutJson("/api/push/subscriptions", new { endpoint, keys = new { p256dh = P256dh, auth = "tBHItJI5svbpez7KI4CCXg" }, content_encoding = "aes128gcm" })).AssertOk().Json();

    Task<ResponseAssert> PutSubscription(string endpoint, string contentEncoding = "aes128gcm") =>
        PutJson("/api/push/subscriptions", new { endpoint, keys = new { p256dh = "abc", auth = "abc" }, content_encoding = contentEncoding });

    async Task<JsonElement> CreateRule(string name = "Pipelines", string[]? listen = null, string? title = null, string? body = null) =>
        (await PostJson("/api/notification-rules", new { name, listen = listen ?? ["pr.*"], title, body })).AssertCreated().Json();

    async Task Trigger(string type, object? payload = null) =>
        (await PostJson("/api/events", new { type, payload = JsonSerializer.Serialize(payload ?? new { }) })).AssertNoContent();

    static async Task ProcessQueue()
    {
        var queue = Inject<PushQueue>();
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
        (await PostJson("/api/push/subscriptions/claim", new { endpoint = "https://fcm.googleapis.com/fcm/send/abc" })).AssertUnauthorized();
        (await Get("/api/notification-rules")).AssertUnauthorized();
        (await PostJson("/api/notification-rules", new { name = "a", listen = new[] { "*" } })).AssertUnauthorized();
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
        foreach (var endpoint in new[] { "https://10.0.0.5:8443/x", "https://127.0.0.1/x", "https://fcm.googleapis.com.evil.com/x", "https://fcm.googleapis.com:8443/x", "https://evilpush.apple.com/x" })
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
        (await PostJson($"/api/push/subscriptions/{bobs}/test", new { title = "Tower", body = "Test" })).AssertNotFound();
        Assert.NotNull(await PushSubscription.FindAsync(bobs));
    }

    [Fact]
    public async Task ABrowserIsEnabledPerWorkspace()
    {
        var alice = await LoginAs();
        var pro = WorkspaceOf(alice);
        var perso = IdOf((await PostJson("/api/workspaces", new { name = "Perso" })).AssertCreated().Json());
        await Subscribe("https://fcm.googleapis.com/fcm/send/laptop");
        await CreateRule(listen: ["*"]);

        (await PutJson("/api/workspaces/current", new { workspace = perso })).AssertOk();
        Assert.Equal(0, (await Get("/api/push/subscriptions")).Json().GetArrayLength());
        await Subscribe("https://fcm.googleapis.com/fcm/send/phone");
        await CreateRule(listen: ["*"]);
        await Trigger("perso.event");

        (await PutJson("/api/workspaces/current", new { workspace = pro.Id })).AssertOk();
        await Trigger("pro.event");
        await ProcessQueue();

        Assert.Equal(
            [("https://fcm.googleapis.com/fcm/send/phone", "Perso · perso.event"), ("https://fcm.googleapis.com/fcm/send/laptop", $"{pro.Name} · pro.event")],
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
        (await PostJson("/api/push/subscriptions/claim", new { endpoint = "https://fcm.googleapis.com/fcm/send/other" })).AssertNoContent();
        Assert.NotNull(await PushSubscription.FindAsync(bobs));
        (await PostJson("/api/push/subscriptions/claim", new { endpoint = "https://fcm.googleapis.com/fcm/send/abc" })).AssertNoContent();
        Assert.Null(await PushSubscription.FindAsync(bobs));
        (await PostJson("/api/push/subscriptions/claim", new { endpoint = "http://push.example.com/abc" })).AssertUnprocessableContent();
    }

    [Fact]
    public async Task ATestNotificationIsSentThenTheSubscriptionDeleted()
    {
        await LoginAs();
        var subscription = IdOf(await Subscribe());

        (await PostJson($"/api/push/subscriptions/{subscription}/test", new { title = "Tower", body = "It works" })).AssertNoContent();
        Assert.Equal("It works", sender.Sent[0].Message["body"]);
        Assert.NotEqual(JsonValueKind.Null, (await Get("/api/push/subscriptions")).Json()[0].GetProperty("last_success_at").ValueKind);

        (await Delete($"/api/push/subscriptions/{subscription}")).AssertNoContent();
        Assert.Equal(0, (await Get("/api/push/subscriptions")).Json().GetArrayLength());
    }

    [Fact]
    public async Task ANotificationShowsTheUploadedIconOfItsWorkspace()
    {
        var workspace = WorkspaceOf(await LoginAs());
        var subscription = IdOf(await Subscribe());
        (await PostJson($"/api/push/subscriptions/{subscription}/test", new { title = "Tower", body = "Without icon" })).AssertNoContent();
        Assert.False(sender.Sent[0].Message.ContainsKey("icon"));

        (await Send(new Request("PUT", $"/api/workspaces/{workspace.Id}/icon", rawBody: Png, cookies: Cookies))).AssertOk();
        var path = $"/api/workspace-icons/{(await Workspace.FindAsync(workspace.Id))!.Icon}";
        (await PostJson($"/api/push/subscriptions/{subscription}/test", new { title = "Tower", body = "With icon" })).AssertNoContent();
        Assert.Equal(path, sender.Sent[1].Message["icon"]);

        await CreateRule();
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

        (await PostJson($"/api/push/subscriptions/{subscription}/test", new { title = "Tower", body = "" })).AssertStatus(502);
        Assert.Null(await PushSubscription.FindAsync(subscription));
    }

    [Fact]
    public async Task ARuleIsCreatedUpdatedAndDeleted()
    {
        await LoginAs();
        var rule = await CreateRule(title: "  Pipeline {payload.status}  ", body: "{payload.title}");
        Assert.Equal("Pipelines", rule.GetProperty("name").GetString());
        Assert.Equal(["pr.*"], rule.GetProperty("listen").EnumerateArray().Select(pattern => pattern.GetString()));
        Assert.Equal("Pipeline {payload.status}", rule.GetProperty("title").GetString());
        Assert.Equal("{payload.title}", rule.GetProperty("body").GetString());
        Assert.True(rule.GetProperty("enabled").GetBoolean());

        var updated = (await PutJson($"/api/notification-rules/{IdOf(rule)}", new { name = "Tasks", listen = new[] { "task.*" }, title = (string?)null, body = "   ", enabled = false })).AssertOk().Json();
        Assert.Equal("Tasks", updated.GetProperty("name").GetString());
        Assert.Equal(["task.*"], updated.GetProperty("listen").EnumerateArray().Select(pattern => pattern.GetString()));
        Assert.Equal(JsonValueKind.Null, updated.GetProperty("title").ValueKind);
        Assert.Equal(JsonValueKind.Null, updated.GetProperty("body").ValueKind);
        Assert.False(updated.GetProperty("enabled").GetBoolean());
        Assert.Equal(1, (await Get("/api/notification-rules")).Json().GetArrayLength());

        (await Delete($"/api/notification-rules/{IdOf(rule)}")).AssertNoContent();
        Assert.Equal(0, (await Get("/api/notification-rules")).Json().GetArrayLength());
    }

    [Fact]
    public async Task AnInvalidRuleIsRefused()
    {
        await LoginAs();
        (await PostJson("/api/notification-rules", new { name = "Empty", listen = Array.Empty<string>() })).AssertUnprocessableContent();
        (await PostJson("/api/notification-rules", new { name = "Bad pattern", listen = new[] { "Task Created" } })).AssertUnprocessableContent();
        (await PostJson("/api/notification-rules", new { name = "", listen = new[] { "*" } })).AssertUnprocessableContent();
        (await PostJson("/api/notification-rules", new { name = "Long", listen = new[] { "*" }, title = new string('a', PushService.MaxTemplateLength + 1) })).AssertUnprocessableContent();
        (await PostJson("/api/notification-rules", new { name = "Not text", listen = new[] { "*" }, body = new { mode = "raw", value = "x" } })).AssertUnprocessableContent();
    }

    [Fact]
    public async Task RulesArePersonal()
    {
        var bob = await LoginAs("bob@tower.test");
        var rule = IdOf(await CreateRule());
        await LogOut();

        var alice = await LoginAs("alice@tower.test");
        // Alice joins Bob's workspace: his rules stay his
        var bobWorkspace = WorkspaceOf(bob).Id;
        await new WorkspaceMember { Workspace = bobWorkspace, User = alice.Id }.SaveAsync();
        (await PutJson("/api/workspaces/current", new { workspace = bobWorkspace })).AssertOk();
        Assert.Equal(0, (await Get("/api/notification-rules")).Json().GetArrayLength());
        (await PutJson($"/api/notification-rules/{rule}", new { name = "Mine", listen = new[] { "*" }, enabled = true })).AssertNotFound();
        (await Delete($"/api/notification-rules/{rule}")).AssertNotFound();
    }

    [Fact]
    public async Task APreviewRendersTheTemplatesOfARule()
    {
        var workspace = WorkspaceOf(await LoginAs()).Name;
        var preview = (await PostJson("/api/notification-rules/preview", new
        {
            title = "{payload.author.name} on {workspace}",
            body = "Pipeline failed ({event})",
            type = "pr.pipeline.failed",
            payload = """{"author":{"name":"Alice"}}""",
        })).AssertOk().Json();
        Assert.Equal($"Alice on {workspace}", preview.GetProperty("title").GetString());
        Assert.Equal("Pipeline failed (pr.pipeline.failed)", preview.GetProperty("body").GetString());

        var defaults = (await PostJson("/api/notification-rules/preview", new { type = "deploy.done", payload = """{"env":"prod","ok":true}""" })).AssertOk().Json();
        Assert.Equal($"{workspace} · deploy.done", defaults.GetProperty("title").GetString());
        Assert.Equal("env: prod, ok: true", defaults.GetProperty("body").GetString());
    }

    [Fact]
    public void TheContentResolvesThePlaceholders()
    {
        var payload = JsonSerializer.Serialize(new { title = "Fix login", author = new { name = "Alice", roles = new[] { "dev" } }, count = 3, empty = "" });
        (string Title, string Body) Content(string? title, string? body = null) => PushService.Content(title, body, "Pro", "task.created", payload);

        Assert.Equal(("Pro · task.created", "Fix login"), Content(null));
        Assert.Equal("3 new tasks by Alice", Content("{payload.count} new tasks by {payload.author.name}").Title);
        Assert.Equal("""{"name":"Alice","roles":["dev"]}""", Content("{payload.author}").Title);
        Assert.Equal("task.created in Pro", Content("{event} in {workspace}").Title);
        Assert.Equal("author.name", Content("author.name").Title);
        // Like the connector handlers: a placeholder without a value stays as written
        Assert.Equal("By {payload.author.email} {unknown}", Content("By {payload.author.email} {unknown}").Title);
        Assert.Equal("{ not a placeholder }", Content("{ not a placeholder }").Title);
        // A template that renders empty: the default text
        Assert.Equal("Fix login", Content(null, "{payload.empty}").Body);

        var longTitle = PushService.Content(new string('a', 150), null, "Pro", "x", "{}").Title;
        Assert.Equal(100, longTitle.Length);
        Assert.EndsWith("…", longTitle);
    }

    [Fact]
    public async Task AMatchingEventIsSentToEveryBrowserOfTheUser()
    {
        var workspace = WorkspaceOf(await LoginAs()).Id;
        await Subscribe("https://fcm.googleapis.com/fcm/send/phone");
        await Subscribe("https://fcm.googleapis.com/fcm/send/laptop");
        var rule = IdOf(await CreateRule(listen: ["deploy.*"], title: "Deployed", body: "{payload.env}"));

        await Trigger("deploy.done", new { env = "prod" });
        await Trigger("task.reminder", new { title = "Ignored" });
        await ProcessQueue();

        Assert.Equal(["https://fcm.googleapis.com/fcm/send/phone", "https://fcm.googleapis.com/fcm/send/laptop"], sender.Sent.Select(sent => sent.Endpoint));
        var message = sender.Sent[0].Message;
        Assert.Equal("Deployed", message["title"]);
        Assert.Equal("prod", message["body"]);
        Assert.Equal($"rule-{rule}-deploy.done", message["tag"]);
        Assert.Matches($@"^/history\?workspace={workspace}&line=\d+$", (string)message["url"]!);
    }

    [Fact]
    public async Task EachMatchingRuleSendsItsNotification()
    {
        await LoginAs();
        await Subscribe();
        await CreateRule("All", ["*"], "All");
        await CreateRule("Deploys", ["deploy.*"], "Deploys");
        var disabled = IdOf(await CreateRule("Off", ["*"], "Off"));
        (await PutJson($"/api/notification-rules/{disabled}", new { name = "Off", listen = new[] { "*" }, enabled = false })).AssertOk();

        await Trigger("deploy.done");
        await ProcessQueue();

        Assert.Equal(["All", "Deploys"], sender.Titles);
    }

    [Fact]
    public async Task NothingIsQueuedWithoutARuleOrKeys()
    {
        await LoginAs();
        await Subscribe();
        await Trigger("deploy.done");
        await ProcessQueue();
        Assert.Empty(sender.Sent);

        await CreateRule(listen: ["*"]);
        ConfigurePush(enabled: false);
        await Trigger("deploy.done");
        ConfigurePush(enabled: true);
        await ProcessQueue();
        Assert.Empty(sender.Sent);
    }

    [Fact]
    public async Task TaskEventsAreNotified()
    {
        await LoginAs();
        await Subscribe();
        await CreateRule(listen: ["task.created"]);

        (await PostJson("/api/tasks", new { title = "Write the docs" })).AssertCreated();
        await ProcessQueue();

        Assert.Equal("Write the docs", sender.Sent[0].Message["body"]);
    }

    [Fact]
    public async Task AGoneSubscriptionIsDeleted()
    {
        await LoginAs();
        var subscription = IdOf(await Subscribe());
        await CreateRule(listen: ["*"]);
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
        await CreateRule(listen: ["*"]);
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
        await CreateRule(listen: ["*"]);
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
        await CreateRule(listen: ["*"]);
        await LogOut();

        await LoginAs("alice@tower.test");
        (await Delete($"/api/workspaces/{aliceWorkspace}/members/{bob.Id}")).AssertNoContent();
        Assert.Equal(0, await NotificationRule.Select().Where("user", bob.Id).CountAsync());
        Assert.Equal(0, await PushSubscription.Select().Where("user", bob.Id).CountAsync());

        await Trigger("deploy.done");
        await ProcessQueue();
        Assert.Empty(sender.Sent);
    }
}
