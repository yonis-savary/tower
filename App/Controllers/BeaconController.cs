using App.Domain.AccessKeys.Connector;
using App.Domain.Beacons;
using App.Mcp;
using App.Middlewares;
using App.Requests;
using App.Resources;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class BeaconController(
    Authentication authentication,
    BeaconService beacons,
    ConnectorPackager connector,
    BeaconResource resource) : Controller
{
    public override void Routes(Router router) =>
        router.Group("/api", [typeof(IsAuthenticated)], routes: [
            Route.Get("/beacons", List),
            Route.Post("/beacons", Create),
            Route.Post("/beacons/{int:beacon}/expire", Expire),
        ]);

    [Endpoint("List beacons", Description = "The beacons of the current workspace, newest first, active or expired: their webhooks, their expiry, the number of events they received, and `history`, the line to give as `parent` to listHistory to read those events", OperationId = "listBeacons")]
    [ResourceResponse(typeof(BeaconResource), IsArray = true, With = ["webhooks"], Description = "The beacons")]
    [McpTool("list_beacons")]
    public async Task<object> List(Request request) => resource.Of(await beacons.ListFor(await CurrentWorkspaceId()));

    [Endpoint("Create beacon", Description = "Opens a beacon for 1 to 168 hours, to react to an outside application (a probe in an app calling Tower). It gets its own webhooks (1 to 5, name and event types) and its own connector configuration, which receives the events of the beacon. Closed by default, it can be opened to the workspace, each way on its own: `receive_workspace` lists the patterns of the workspace events its configuration also receives (a live handler answering `test.a` with `test.b` reaches it with [\"test.b\"]); `emit_to_workspace` sends the events of the beacon (the calls of its webhooks, the next events of its connector) to the whole workspace too: its devices, notifications and live handlers. Open it only as far as the user needs. The answer is the only one giving the secrets: each webhook is called with POST on the address of Tower followed by its `path`, with its secret in the `X-Tower-Secret` header and a JSON object as body; `config` is the `config.json` of the connector (`python3 tower-connector.pyz config.json --handler \"<command>\"`), whose handlers stay on the device. A workspace has 5 active beacons at most. When the beacon expires, its webhooks answer 410 and its connectors are disconnected", OperationId = "createBeacon")]
    [ResourceResponse(typeof(BeaconResource), Key = "beacon", With = ["webhooks"], Status = StatusCode.Created, Json = """
        {
            "webhooks": [{"id": 4, "name": "Laravel probe", "path": "/api/hooks/0b6f1c1e-7f0a-4b5e-9c1d-2a3b4c5d6e7f", "secret": "whsec_abcdef"}],
            "config": {"tower_url": "ws://localhost:8081/devices", "client_id": "twr_abcdef", "secret": "abcdef"}
        }
        """, Description = "The beacon, the secrets of its webhooks and its connector configuration")]
    [RawResponse(Status = StatusCode.Conflict, Json = """{"error": "The workspace already has 5 active beacons"}""", Description = "Expire a beacon before opening another one")]
    [McpTool("create_beacon", write: true)]
    public async Task<Response> Create(CreateBeaconRequest request)
    {
        var created = await beacons.Create(
            await CurrentWorkspaceId(),
            CurrentUserId(authentication),
            request.Validated<string>("name")!,
            (int)request.Validated<long>("hours"),
            request.Webhooks(),
            request.ReceiveWorkspace(),
            request.Validated<bool?>("emit_to_workspace") ?? false);
        if (created is null)
            return Response.Json(new { error = $"The workspace already has {BeaconService.MaxActive} active beacons" }, StatusCode.Conflict);

        return Response.Json(new Dictionary<string, object?>
        {
            ["beacon"] = resource.Of(created.Beacon),
            ["webhooks"] = created.Webhooks.Select(webhook => new
            {
                id = webhook.Webhook.Id,
                name = webhook.Webhook.Name,
                path = $"/api/hooks/{webhook.Webhook.Uuid}",
                secret = webhook.Secret,
            }).ToList(),
            ["config"] = connector.ConfigFor(created.Key, created.KeySecret, connector.WebsocketUrl(request)),
        }, StatusCode.Created);
    }

    [Endpoint("Expire beacon", Description = "Ends a beacon before its expiry, once it is no longer needed: its webhooks answer 410 and its connectors are disconnected. An expired beacon does not open again", OperationId = "expireBeacon")]
    [ResourceResponse(typeof(BeaconResource), With = ["webhooks"], Description = "The expired beacon")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Beacon not found"}""", Description = "No such beacon in the current workspace")]
    [RawResponse(Status = StatusCode.Conflict, Json = """{"error": "This beacon is already expired"}""", Description = "The beacon reached its expiry, or was expired before")]
    [McpTool("expire_beacon", write: true)]
    public async Task<object> Expire(Request request, long beacon)
    {
        if (await beacons.Find(await CurrentWorkspaceId(), beacon) is not { } found)
            return Response.Json(new { error = "Beacon not found" }, StatusCode.NotFound);

        return await beacons.Expire(found, CurrentUserId(authentication))
            ? resource.Of(found)
            : Response.Json(new { error = "This beacon is already expired" }, StatusCode.Conflict);
    }
}
