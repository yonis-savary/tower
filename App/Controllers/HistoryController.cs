using App.Domain.Histories;
using App.Infrastructure.Mcp;
using App.Middlewares;
using App.Requests.Histories;
using App.Resources;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class HistoryController(HistoryService history) : Controller
{
    const int RecentLimit = 15;


    public override void Routes(Router router) =>
        router.Group(
            "/api",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Get("/history", List),
                Route.Get("/history/events", RecentEvents),
                Route.Get("/history/{int:line}/deliveries", Deliveries),
            ]);


    [Endpoint(
        "List history",
        Description = "The history of the current workspace, newest first, by pages of 50 lines. A line with `children` has lines listed under it : give its id as `parent` to read them",
        OperationId = "listHistory")]
    [ResourceResponse(
        typeof(HistoryResource),
        IsArray = true,
        Description = "The lines older than `before`, or the latest ones")]
    [McpTool("list_history")]
    public async Task<object> List(ListHistoryRequest request, HistoryResource resource)
    {
        var lines = await history.Page(
            await CurrentWorkspaceId(),
            request.Validated<long?>("before"),
            request.Validated<long?>("parent"));
        return resource.Of(lines);
    }


    [Endpoint(
        "List recent events",
        Description = "The last events sent to the devices of the current workspace, newest first, with how their deliveries went",
        OperationId = "listRecentEvents")]
    [ResourceResponse(
        typeof(RecentEventResource),
        IsArray = true,
        Description = "The last 15 events")]
    public async Task<object> RecentEvents(Request request, RecentEventResource resource) =>
        resource.Of(await history.RecentEvents(await CurrentWorkspaceId(), RecentLimit));


    [Endpoint(
        "List event deliveries",
        Description = "The devices an event of the history was sent to, with their response",
        OperationId = "listEventDeliveries")]
    [ResourceResponse(
        typeof(EventDeliveryResource),
        IsArray = true,
        Description = "One delivery per contacted device")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "History line not found"}""",
        Description = "No such line in the current workspace")]
    [McpTool("list_event_deliveries")]
    public async Task<object> Deliveries(Request request, long line, EventDeliveryResource resource)
    {
        if (await history.Find(await CurrentWorkspaceId(), line) is not { } found)
            return Response.Json(new { error = "History line not found" }, StatusCode.NotFound);

        return resource.Of(await history.DeliveriesOf(found));
    }
}
