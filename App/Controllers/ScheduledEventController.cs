using App.Domain.Events;
using App.Domain.Histories;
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

public sealed class ScheduledEventController(
    Authentication authentication,
    ScheduledEventService schedules,
    EventService events,
    HistoryService history,
    ScheduledEventResource resource) : Controller
{
    public override void Routes(Router router)
    {
        router.Group("/api", [typeof(IsAuthenticated)], routes: [
            Route.Get("/scheduled-events", List),
            Route.Post("/scheduled-events", Create),
            Route.Put("/scheduled-events/{int:schedule}", Update),
            Route.Delete("/scheduled-events/{int:schedule}", Delete),
            Route.Post("/scheduled-events/{int:schedule}/trigger", Trigger),
        ]);
    }

    [Endpoint("List scheduled events", Description = "The scheduled events of the current workspace, oldest first", OperationId = "listScheduledEvents")]
    [ResourceResponse(typeof(ScheduledEventResource), IsArray = true, Description = "The scheduled events")]
    [McpTool("list_scheduled_events")]
    public async Task<object> List(Request request) => resource.Of(await schedules.ListFor(await CurrentWorkspaceId()));

    [Endpoint("Create scheduled event", Description = "Schedules an enabled event in the current workspace : recurring with `cron`, or once at `run_at` (server time), to the minute", OperationId = "createScheduledEvent")]
    [ResourceResponse(typeof(ScheduledEventResource), Status = StatusCode.Created, Description = "The scheduled event")]
    public async Task<Response> Create(ScheduledEventRequest request)
    {
        var schedule = await schedules.Create(
            await CurrentWorkspaceId(),
            request.Validated<string>("name")!,
            request.Validated<string>("type")!,
            request.Validated<string>("payload")!,
            request.Validated<string>("cron"),
            request.RunAt());
        await history.Log(schedule.Workspace, "schedule.created", Named(schedule.Name), user: CurrentUserId(authentication));

        return Response.Json(resource.Of(schedule), StatusCode.Created);
    }

    [Endpoint("Update scheduled event", Description = "Changes the event, the timing and the state of a scheduled event of the current workspace", OperationId = "updateScheduledEvent")]
    [ResourceResponse(typeof(ScheduledEventResource), Description = "The scheduled event")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Scheduled event not found"}""", Description = "No such scheduled event in the current workspace")]
    public async Task<object> Update(UpdateScheduledEventRequest request, long schedule)
    {
        if (await schedules.Find(await CurrentWorkspaceId(), schedule) is not { } found)
            return NotFound();

        var wasEnabled = found.Enabled;
        var enabled = request.Validated<bool>("enabled");
        await schedules.Update(
            found,
            request.Validated<string>("name")!,
            request.Validated<string>("type")!,
            request.Validated<string>("payload")!,
            request.Validated<string>("cron"),
            request.RunAt(),
            enabled);

        if (wasEnabled != enabled)
            await history.Log(found.Workspace, enabled ? "schedule.enabled" : "schedule.disabled", Named(found.Name), user: CurrentUserId(authentication));

        return resource.Of(found);
    }

    [Endpoint("Delete scheduled event", Description = "Deletes a scheduled event of the current workspace. The events it triggered stay in the history", OperationId = "deleteScheduledEvent")]
    [NoContentResponse("The scheduled event is deleted")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Scheduled event not found"}""", Description = "No such scheduled event in the current workspace")]
    public async Task<Response> Delete(Request request, long schedule)
    {
        if (await schedules.Find(await CurrentWorkspaceId(), schedule) is not { } found)
            return NotFound();

        await schedules.Delete(found);
        await history.Log(found.Workspace, "schedule.deleted", Named(found.Name), user: CurrentUserId(authentication));

        return Response.NoContent();
    }

    [Endpoint("Trigger scheduled event", Description = "Launches the event of a scheduled event of the current workspace now, without changing its schedule", OperationId = "triggerScheduledEvent")]
    [NoContentResponse("The event is launched")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Scheduled event not found"}""", Description = "No such scheduled event in the current workspace")]
    public async Task<Response> Trigger(Request request, long schedule)
    {
        var workspace = await CurrentWorkspaceId();
        if (await schedules.Find(workspace, schedule) is not { } found)
            return NotFound();

        await events.TriggerAsUser(workspace, CurrentUserId(authentication), found.Type, found.Payload);
        return Response.NoContent();
    }

    static Dictionary<string, object?> Named(string name) => new() { ["name"] = name };

    static Response NotFound() => Response.Json(new { error = "Scheduled event not found" }, StatusCode.NotFound);
}
