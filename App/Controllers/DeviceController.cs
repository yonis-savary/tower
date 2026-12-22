using App.Channels;
using App.Middlewares;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class DeviceController(DevicesChannel devices) : Controller
{
    public override void Routes(Router router) =>
        router.Group(
            "/api",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Post("/devices/{uuid}/disconnect", Disconnect),
            ]);


    [Endpoint(
        "Disconnect device",
        Description = "Closes the connection of a device of the current workspace. The connector stops until it is launched again",
        OperationId = "disconnectDevice")]
    [NoContentResponse("The device is asked to disconnect, if it is still connected")]
    public async Task<Response> Disconnect(Request request, string uuid)
    {
        await devices.DisconnectDevice(await CurrentWorkspaceId(), uuid, "disconnected_by_user");
        return Response.NoContent();
    }
}
