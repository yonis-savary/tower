using App.Domain.Events;
using App.Infrastructure.Mcp;
using App.Middlewares;
using App.Requests.Events;
using App.Resources;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class EventController(Authentication authentication, EventService events, QuickActionResource resource)
    : Controller
{
    public override void Routes(Router router)
    {
        router.Group(
            "/api",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Post("/events", Trigger),
                Route.Get("/events/suggestions", Suggestions),
                Route.Get("/quick-actions", ListQuickActions),
                Route.Post("/quick-actions", CreateQuickAction),
                Route.Delete("/quick-actions/{int:action}", DeleteQuickAction),
                Route.Post("/quick-actions/{int:action}/trigger", TriggerQuickAction),
            ]);
    }


    [Endpoint(
        "Trigger event",
        Description = "Journals an event and sends it to the connected devices of the current workspace",
        OperationId = "triggerEvent")]
    [NoContentResponse("The event is launched")]
    [McpTool("trigger_event", write: true)]
    public async Task<Response> Trigger(TriggerEventRequest request)
    {
        await events.TriggerAsUser(
            await CurrentWorkspaceId(),
            CurrentUserId(authentication),
            request.Validated<string>("type")!,
            request.Validated<string>("payload")!);
        return Response.NoContent();
    }


    [Endpoint(
        "Suggest event types",
        Description = "The event types already used in the current workspace, by source : quick actions (`quick_action`), the next events of the handlers of the device configurations (`device_handler`), and recently triggered events (`history`). The events Tower sends by itself (`task.*`, `pr.*`, `jira.issue.*`...) are not listed",
        OperationId = "suggestEventTypes")]
    [RawResponse(
        Json = """[{"source": "quick_action", "types": ["deploy.start", "notify.phone"]}, {"source": "history", "types": ["deploy.start"]}]""",
        Description = "One entry per source that has types, each type once per source, sorted")]
    [McpTool("suggest_event_types")]
    public async Task<IReadOnlyList<object>> Suggestions(Request request) =>
        await events.SuggestedTypes(await CurrentWorkspaceId());


    [Endpoint(
        "List quick actions",
        Description = "The predefined events of the current workspace. `parameters` lists the {{name}} or {{name=default}} placeholders of the payload, to give in the `values` of triggerQuickAction",
        OperationId = "listQuickActions")]
    [ResourceResponse(
        typeof(QuickActionResource),
        IsArray = true,
        Description = "The quick actions")]
    [McpTool("list_quick_actions")]
    public async Task<object> ListQuickActions(Request request) =>
        resource.Of(await events.ListQuickActions(await CurrentWorkspaceId()));


    [Endpoint(
        "Create quick action",
        Description = "Saves a predefined event in the current workspace",
        OperationId = "createQuickAction")]
    [ResourceResponse(
        typeof(QuickActionResource),
        Status = StatusCode.Created,
        Description = "The quick action")]
    public async Task<Response> CreateQuickAction(CreateQuickActionRequest request)
    {
        var action = await events.CreateQuickAction(
            await CurrentWorkspaceId(),
            request.Validated<string>("name")!,
            request.Validated<string>("description"),
            request.Validated<string>("type")!,
            request.Validated<string>("payload")!);

        return Response.Json(resource.Of(action), StatusCode.Created);
    }


    [Endpoint(
        "Delete quick action",
        Description = "Deletes a quick action of the current workspace",
        OperationId = "deleteQuickAction")]
    [NoContentResponse("The quick action is deleted")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Quick action not found"}""",
        Description = "No such quick action in the current workspace")]
    public async Task<Response> DeleteQuickAction(Request request, long action)
    {
        if (await events.FindQuickAction(await CurrentWorkspaceId(), action) is not { } found)
            return QuickActionNotFound();

        await events.DeleteQuickAction(found);
        return Response.NoContent();
    }


    [Endpoint(
        "Trigger quick action",
        Description = "Launches the event predefined by a quick action of the current workspace. Give the `parameters` of listQuickActions in `values`, by name : those without a `default` are required. A value replaces its placeholder as text : inside quotes in the payload it stays a string, bare it must be JSON (a number, true, an object...). A value that is not a string is written as JSON",
        OperationId = "triggerQuickAction")]
    [NoContentResponse("The event is launched")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Quick action not found"}""",
        Description = "No such quick action in the current workspace")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "Missing values for env"}""",
        Description = "A missing or unknown value, or values that do not give a JSON object")]
    [McpTool("trigger_quick_action", write: true)]
    public async Task<Response> TriggerQuickAction(TriggerQuickActionRequest request, long action)
    {
        var workspace = await CurrentWorkspaceId();
        if (await events.FindQuickAction(workspace, action) is not { } found)
            return QuickActionNotFound();

        return await events.TriggerQuickAction(workspace, CurrentUserId(authentication), found, request.Values()) is
            { } refusal
            ? Response.Json(new { error = refusal.Message }, StatusCode.UnprocessableContent)
            : Response.NoContent();
    }


    static Response QuickActionNotFound() =>
        Response.Json(
            new { error = "Quick action not found" },
            StatusCode.NotFound);
}
