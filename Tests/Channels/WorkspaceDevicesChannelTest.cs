using App.Channels;
using App.Models;
using Cube.Security;
using Cube.Testing;
using Cube.Web.Http;
using Cube.Web.Websockets;
using Tests.Support;

namespace Tests.Channels;

public sealed class WorkspaceDevicesChannelTest : CubeTestCase
{
    readonly WorkspaceDevicesChannel channel = new();
    readonly User user;
    readonly Workspace workspace;
    readonly Workspace other;


    public WorkspaceDevicesChannelTest()
    {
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
        other = new Workspace
        {
            Name = "Someone else's",
            Author = user.Id,
        }.Save();
    }


    [Fact]
    public async Task OnlyAMemberFollowsTheDevicesOfAWorkspace()
    {
        Assert.Equal("Authentication required", await Authorize(workspace));

        Authentication.Instance.Login(user);

        Assert.Equal("Not a member of this workspace", await Authorize(other));
        Assert.Null(await Authorize(workspace));
    }


    [Fact]
    public async Task ASubscribedBrowserReceivesTheConnectedDevices()
    {
        var socket = new RecordingWebSocket();
        var path = channel.GetPath(workspace.Id);
        var subscriber = new ChannelSubscriber(channel, path, channel.Match(path)!, new Request("GET", path), socket);

        await channel.OnSubscribe(subscriber);

        Assert.Equal(
            new Dictionary<string, object?>
            {
                ["type"] = "devices.list",
                ["devices"] = new List<object?>(),
            },
            socket.Sent.Single());
    }


    Task<string?> Authorize(Workspace target)
    {
        var path = channel.GetPath(target.Id);
        return channel.Authorize(channel.Match(path)!, new Request("GET", path));
    }
}
