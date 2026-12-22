using System.Net.WebSockets;
using App.Channels;
using App.Domain.AccessKeys;
using App.Domain.Histories;
using App.Domain.Workspaces;
using App.Models;
using Cube.Testing;
using Cube.Web.Http;
using Cube.Web.Websockets;
using Cube.Web.Websockets.Relays;
using Tests.Support;

namespace Tests.Channels;

public sealed class DevicesChannelTest : CubeTestCase
{
    const string Secret = "secret-of-the-test-key";

    readonly DevicesChannel channel;
    readonly ConnectedDevices devices;
    readonly User user;
    readonly Workspace workspace;


    public DevicesChannelTest()
    {
        var signals = new WorkspaceSignals(new WorkspaceDevicesChannel());
        channel = new DevicesChannel(new AccessKeyService(), new HistoryService(signals));
        devices = new ConnectedDevices(new WorkspaceDevicesChannel());

        user = new User
        {
            Email = "ada@tower.test",
            PasswordHash = "x",
            CreatedAt = DateTime.UtcNow,
        }.Save();
        workspace = new Workspace
        {
            Name = "Tower",
            Author = user.Id,
        }.Save();
        new WorkspaceMember
        {
            Workspace = workspace.Id,
            User = user.Id,
        }.Save();
    }


    [Fact]
    public async Task AWrongSecretIsRefused()
    {
        var key = CreateKey(["*"]);

        Assert.Equal(
            "Invalid credentials",
            await channel.Authorize(new Dictionary<string, string>(), HandshakeOf(key, "wrong")));
        Assert.Null(await channel.Authorize(new Dictionary<string, string>(), HandshakeOf(key)));
    }


    [Fact]
    public async Task AConnectedDeviceIsToldItsConnectionAndWorkspaceAndLogged()
    {
        var (subscriber, socket) = Subscriber(CreateKey(["*"]));

        await Run(() => channel.OnSubscribe(subscriber));

        var connection = socket.Sent.Single();
        Assert.Equal("connection", connection["type"]);
        Assert.Equal("Tower", connection["workspace_name"]);
        var line = History.Select()
            .Where("type", "device.connected")
            .First()!;
        Assert.Equal("device", line.Origin);
        Assert.Contains("\"hostname\":\"laptop-of-ada\"", line.Details);
    }


    [Fact]
    public async Task AnEventReachesTheDevicesListeningToIt()
    {
        var (listening, listeningSocket) = Subscriber(CreateKey(["deploy.*"]));
        var (deaf, deafSocket) = Subscriber(CreateKey(["task.*"]));
        await Run(async () =>
        {
            await channel.OnSubscribe(listening);
            await channel.OnSubscribe(deaf);

            Assert.True(await channel.Deliver(listening, EventSignal("deploy.start")));
            Assert.False(await channel.Deliver(deaf, EventSignal("deploy.start")));
        });

        var delivered = listeningSocket.Sent.Last();
        Assert.Equal("event", delivered["type"]);
        Assert.Equal("deploy.start", delivered["event"]);
        Assert.Equal(new Dictionary<string, object?> { ["branch"] = "main" }, delivered["payload"]);
        AssertModelExists<EventDelivery>(
            new Dictionary<string, object?>
            {
                ["id"] = delivered["delivery"],
                ["status"] = "pending",
            });
        Assert.Single(deafSocket.Sent);
    }


    [Fact]
    public async Task ARevokedKeyReceivesNothingMore()
    {
        var key = CreateKey(["*"]);
        var (subscriber, _) = Subscriber(key);
        await Run(async () =>
        {
            await channel.OnSubscribe(subscriber);
            key.RevokedAt = DateTime.UtcNow;
            key.Save();

            Assert.False(await channel.Deliver(subscriber, EventSignal("deploy.start")));
        });
    }


    [Fact]
    public async Task DisconnectingAKeyClosesItsConnectionsWithTheReason()
    {
        var key = CreateKey(["*"]);
        var (closed, closedSocket) = Subscriber(key);
        var (kept, keptSocket) = Subscriber(CreateKey(["*"]));
        await Run(async () =>
        {
            await channel.OnSubscribe(closed);
            await channel.OnSubscribe(kept);

            var signal = Signal(
                new
                {
                    type = "disconnect",
                    access_key = key.Id,
                    reason = "key_revoked",
                });
            Assert.True(await channel.Deliver(closed, signal));
            Assert.False(await channel.Deliver(kept, signal));
            await channel.OnUnsubscribe(closed);
        });

        Assert.Equal(
            new Dictionary<string, object?>
            {
                ["type"] = "disconnect",
                ["reason"] = "key_revoked",
            },
            closedSocket.Sent.Last());
        Assert.Equal("key_revoked", closedSocket.CloseReason);
        Assert.Equal(WebSocketState.Open, keptSocket.State);
        var line = History.Select()
            .Where("type", "device.disconnected")
            .First()!;
        Assert.Contains("\"reason\":\"key_revoked\"", line.Details);
    }


    [Fact]
    public async Task TheAnswerOfADeviceIsRecordedOnItsDelivery()
    {
        var (subscriber, socket) = Subscriber(CreateKey(["*"]));
        await Run(async () =>
        {
            await channel.OnSubscribe(subscriber);
            await channel.Deliver(subscriber, EventSignal("deploy.start"));
            var delivery = socket.Sent.Last()["delivery"];

            await channel.Receive(
                subscriber,
                $$"""{"type": "response", "delivery": {{delivery}}, "status": "succeeded", "exit_code": 0, "output": "done"}""",
                null);

            AssertModelExists<EventDelivery>(
                new Dictionary<string, object?>
                {
                    ["id"] = delivery,
                    ["status"] = "succeeded",
                    ["exit_code"] = 0,
                    ["response"] = "done",
                });
        });
    }


    [Fact]
    public async Task TheNextEventsFollowAFinalAnswerButNeverRepeatTheAnsweredOne()
    {
        var (subscriber, socket) = Subscriber(CreateKey(["*"]));
        await Run(async () =>
        {
            await channel.OnSubscribe(subscriber);
            await channel.Deliver(subscriber, EventSignal("backup.run"));
            var delivery = socket.Sent.Last()["delivery"];
            var answered = History.Select()
                .Where("type", "event.triggered")
                .First()!.Id;

            await channel.Receive(
                subscriber,
                $$"""{"type": "response", "delivery": {{delivery}}, "status": "running", "next": [{"type": "backup.done"}]}""",
                null);
            Assert.Empty(ChainedLines());

            await channel.Receive(
                subscriber,
                $$"""{"type": "response", "delivery": {{delivery}}, "status": "succeeded", "next": [{"type": "backup.done", "payload": {"size": 3, "files": ["a", "b"] } }, {"type": "notify.phone"}, {"type": "backup.run"}]}""",
                null);

            var lines = ChainedLines();
            Assert.Equal(
                [
                    $$$"""{"event":"backup.done","payload":{"size":3,"files":["a","b"]},"device":"laptop-of-ada","answering":{{{answered}}}}""",
                    $$$"""{"event":"notify.phone","payload":{},"device":"laptop-of-ada","answering":{{{answered}}}}"""
                ],
                lines.Select(line => line.Details));
        });
    }


    [Fact]
    public async Task TheConfigurationCanRefuseTheNextEvents()
    {
        Cube.Core.Scope.Current.Provide(
            new App.Domain.AccessKeys.Connector.ConnectorConfiguration(allowNextEvents: false));
        var (subscriber, socket) = Subscriber(CreateKey(["*"]));
        await Run(async () =>
        {
            await channel.OnSubscribe(subscriber);
            await channel.Deliver(subscriber, EventSignal("backup.run"));
            var delivery = socket.Sent.Last()["delivery"];

            await channel.Receive(
                subscriber,
                $$"""{"type": "response", "delivery": {{delivery}}, "status": "succeeded", "next": [{"type": "backup.done"}]}""",
                null);
        });

        Assert.Empty(ChainedLines());
    }


    [Fact]
    public void TheNextEventsAreValidated()
    {
        var rule = channel.GetMessageRule()!;

        bool IsValid(string next) =>
            rule.Validate(
                    Cube.Helpers.JsonHelpers.Parse(
                        $$"""{"type": "response", "delivery": 1, "status": "succeeded", "next": {{next}}}"""))
                .IsValid;

        Assert.True(IsValid("""[{"type": "a.b", "payload": {"x": 1}}, {"type": "c"}]"""));
        Assert.True(IsValid("""[{"type": "a.b", "payload": {}}]"""));
        Assert.False(IsValid("""[{"type": "Not A Type"}]"""));
        Assert.False(IsValid("""[{"type": "a.b", "payload": [1, 2]}]"""));
        Assert.False(IsValid("""[{"type": "a.b", "payload": "text"}]"""));
        Assert.False(IsValid($"[{string.Join(", ", Enumerable.Repeat("""{"type": "a.b"}""", 11))}]"));
    }


    static IReadOnlyList<History> ChainedLines() =>
        History.Select()
            .Where("type", "event.triggered")
            .Where("origin", "device")
            .Order("id", "ASC")
            .Fetch();


    Task Run(Func<Task> test) =>
        ConnectedDevices.WithInstanceAsync(
            devices,
            async () =>
            {
                await test();
                return true;
            });


    AccessKey CreateKey(IReadOnlyList<string> listen) =>
        new AccessKey
        {
            Workspace = workspace.Id,
            Name = $"key-{Guid.NewGuid():N}",
            ClientId = $"twr_{Guid.NewGuid():N}",
            SecretHash = AccessKeyService.HashSecret(Secret),
            Listen = listen,
            CreatedBy = user.Id,
            CreatedAt = DateTime.UtcNow,
        }.Save();


    static Request HandshakeOf(AccessKey key, string secret = Secret) =>
        new(
            "GET",
            "/devices",
            headers: new Dictionary<string, string>
            {
                [DevicesChannel.HeaderClientId] = key.ClientId,
                [DevicesChannel.HeaderSecret] = secret,
                [DevicesChannel.HeaderHostname] = "laptop\u0007-of-ada",
                [DevicesChannel.HeaderDeviceType] = "laptop",
            });


    (ChannelSubscriber, RecordingWebSocket) Subscriber(AccessKey key)
    {
        var socket = new RecordingWebSocket();
        return (new ChannelSubscriber(channel, "/devices", new Dictionary<string, string>(), HandshakeOf(key), socket),
            socket);
    }


    WebsocketSignal EventSignal(string @event)
    {
        var line = new History
        {
            Workspace = workspace.Id,
            Type = "event.triggered",
            Origin = "user",
            Details = $$$"""{"event":"{{{@event}}}","payload":{}}""",
            CreatedAt = DateTime.UtcNow,
        }.Save();
        return Signal(
            new
            {
                type = "event",
                workspace = workspace.Id,
                id = line.Id,
                @event,
                payload = """{"branch": "main"}""",
            });
    }


    static WebsocketSignal Signal(object data) =>
        new(typeof(DevicesChannel).FullName!, "/devices", System.Text.Json.JsonSerializer.Serialize(data));
}
