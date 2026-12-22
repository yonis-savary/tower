using App.Domain.Workspaces;
using Cube.Security;
using Cube.Web.Http;
using Cube.Web.Websockets;

namespace App.Channels;

public sealed class WorkspaceDevicesChannel : Channel
{
    public override string Route => "/workspaces/{int:workspace}/devices";


    public override async Task<string?> Authorize(IReadOnlyDictionary<string, string> slugs, Request request)
    {
        var authentication = Authentication.Instance;
        if (!authentication.IsLogged())
            return "Authentication required";

        var isMember = await Inject<WorkspaceService>()
            .IsMember(CurrentUserId(authentication), long.Parse(slugs["workspace"]));
        return isMember ? null : "Not a member of this workspace";
    }


    // Also tells the browser its subscription was accepted: a refused socket opens too
    public override Task OnSubscribe(ChannelSubscriber subscriber) =>
        subscriber.Send(
            new
            {
                type = "devices.list",
                devices = ConnectedDevices.Instance.ListFor(long.Parse(subscriber.Slugs["workspace"])),
            });
}
