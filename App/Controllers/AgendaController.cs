using App.Domain.Agenda;
using App.Domain.Workspaces;
using App.Mcp;
using App.Middlewares;
using App.Models;
using App.Requests;
using App.Resources;
using Cube.Data;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class AgendaController(
    Authentication authentication,
    WorkspaceService workspaces,
    AgendaService agenda,
    ScheduleOccurrences occurrences,
    AgendaItemResource resource,
    DateTimeConfiguration dates) : Controller
{
    public override void Routes(Router router) =>
        router.Group("/api/agenda", [typeof(IsAuthenticated)], routes: [
            Route.Get("/items", List),
            Route.Post("/items", Create),
            Route.Put("/items/{int:item}", Update),
            Route.Delete("/items/{int:item}", Delete),
            Route.Get("/schedules", Schedules),
        ]);

    [Endpoint("List agenda items", Description = "The agenda items overlapping [from, to) (ISO 8601 with their offset, or server time without one ; at most 62 days apart), earliest first, with their participants. A recurring item (`recurrence` set) is listed once per occurrence in the range, with the dates of that occurrence and its `occurrence` day, which names it to `update_agenda_item`. `workspaces` lists the ids to read, separated by commas : the current workspace when left out. `participants` (user ids, separated by commas) keeps the items one of them takes part in, plus those without participants. An agent only reads the workspace of its token", OperationId = "listAgendaItems")]
    [ResourceResponse(typeof(AgendaItemResource), IsArray = true, With = ["participants._user"], Description = "The agenda items")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Workspace not found"}""", Description = "The current user is not a member of a listed workspace")]
    [McpTool("list_agenda_items")]
    public async Task<object> List(ListAgendaItemsRequest request)
    {
        if (await RequestedWorkspaces(request) is not { } requested)
            return WorkspaceNotFound();

        return resource.Of(await agenda.ListIn(requested, request.From(), request.To(), request.Participants()));
    }

    [Endpoint("Create agenda item", Description = "Adds an item to the agenda of `workspace` (the current workspace when left out). Dates are ISO 8601 with their offset, or server time without one ; `ends_at` is exclusive : an all-day item of one day ends at midnight the next day. Participants are members of that workspace. `color` (#rrggbb) replaces the color of the workspace, null keeps it. `recurrence` repeats the item from its dates : `frequency` daily, weekly, monthly or yearly, every `interval` periods (1 by default), on ISO `weekdays` for a weekly item (1 = Monday, the day it starts by default), until the day `until` included (forever when null). A monthly or yearly item skips the months without its day", OperationId = "createAgendaItem")]
    [ResourceResponse(typeof(AgendaItemResource), Status = StatusCode.Created, With = ["participants._user"], Description = "The agenda item")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Workspace not found"}""", Description = "The current user is not a member of this workspace")]
    [RawResponse(Status = StatusCode.UnprocessableContent, Json = """{"error": "Every participant must be a member of the workspace"}""", Description = "A participant is not a member of the workspace, or an invalid field")]
    [McpTool("create_agenda_item", write: true)]
    public async Task<Response> Create(CreateAgendaItemRequest request)
    {
        var workspace = request.Validated<long?>("workspace") ?? await CurrentWorkspaceId();
        if (!(await Reachable()).Contains(workspace))
            return WorkspaceNotFound();

        return await agenda.Create(workspace, CurrentUserId(authentication), request.Data(dates)) is { } item
            ? Response.Json(resource.Of(item), StatusCode.Created)
            : ParticipantsRefused();
    }

    [Endpoint("Update agenda item", Description = "Replaces the title, description, dates, link, color, participants and recurrence of an agenda item. It stays in its workspace. Without `occurrence`, the dates are those of the first occurrence. For a recurring item, `occurrence` (the day a listed occurrence gives) makes the dates those of that occurrence, and `scope` tells what changes : `occurrence` (the default) moves it out of its item, as an item of its own happening once ; `following` ends the item the day before and starts a new one ; `series` moves every occurrence as this one moves. The answer is the item holding the change", OperationId = "updateAgendaItem")]
    [ResourceResponse(typeof(AgendaItemResource), With = ["participants._user"], Description = "The agenda item")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Agenda item not found"}""", Description = "No such item in a workspace of the current user, or no such occurrence of it")]
    [RawResponse(Status = StatusCode.UnprocessableContent, Json = """{"error": "Every participant must be a member of the workspace"}""", Description = "A participant is not a member of the workspace, or an invalid field")]
    [McpTool("update_agenda_item", write: true)]
    public async Task<object> Update(UpdateAgendaItemRequest request, long item)
    {
        if (await agenda.Find(await Reachable(), item) is not { } found)
            return ItemNotFound();

        AgendaItem? occurrence = null;
        if (AgendaItemRequest.OccurrenceOf(request) is { } day && (occurrence = agenda.OccurrenceOf(found, day)) is null)
            return ItemNotFound();

        return await agenda.Update(found, CurrentUserId(authentication), request.Data(dates), occurrence, AgendaItemRequest.ScopeOf(request)) is { } updated
            ? resource.Of(updated)
            : ParticipantsRefused();
    }

    [Endpoint("Delete agenda item", Description = "Deletes an agenda item and its participants, every occurrence of a recurring one. With `occurrence`, `scope` tells which occurrences go : `occurrence` (the default) that one only, `following` this one and the next ones, `series` all of them", OperationId = "deleteAgendaItem")]
    [NoContentResponse("The agenda item is deleted")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Agenda item not found"}""", Description = "No such item in a workspace of the current user, or no such occurrence of it")]
    public async Task<Response> Delete(DeleteAgendaItemRequest request, long item)
    {
        if (await agenda.Find(await Reachable(), item) is not { } found)
            return ItemNotFound();

        AgendaItem? occurrence = null;
        if (AgendaItemRequest.OccurrenceOf(request) is { } day && (occurrence = agenda.OccurrenceOf(found, day)) is null)
            return ItemNotFound();

        await agenda.Delete(found, CurrentUserId(authentication), occurrence, AgendaItemRequest.ScopeOf(request));
        return Response.NoContent();
    }

    [Endpoint("List schedule occurrences", Description = "The runs of the enabled scheduled events in [from, to) (ISO 8601 with their offset, or server time without one ; at most 62 days apart), earliest first. A schedule running several times an hour gives one `frequent` occurrence a day, at its first run, with its number of `runs` that day", OperationId = "listAgendaSchedules")]
    [RawResponse(Json = """[{"schedule": 3, "workspace": 1, "name": "Standup", "type": "standup.remind", "at": "2026-11-24T09:00:00+01:00", "frequent": false, "runs": 1}]""", Description = "The occurrences")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Workspace not found"}""", Description = "The current user is not a member of a listed workspace")]
    public async Task<object> Schedules(AgendaRangeRequest request)
    {
        if (await RequestedWorkspaces(request) is not { } requested)
            return WorkspaceNotFound();

        return (await occurrences.Between(requested, request.From(), request.To())).Select(occurrence => new
        {
            schedule = occurrence.Schedule,
            workspace = occurrence.Workspace,
            name = occurrence.Name,
            type = occurrence.Type,
            at = occurrence.At,
            frequent = occurrence.Frequent,
            runs = occurrence.Runs,
        }).ToList();
    }

    async Task<IReadOnlyList<long>?> RequestedWorkspaces(AgendaRangeRequest request)
    {
        var requested = request.Workspaces() ?? [await CurrentWorkspaceId()];
        var reachable = await Reachable();

        return requested.All(reachable.Contains) ? requested : null;
    }

    async Task<IReadOnlyList<long>> Reachable() => await workspaces.ReachableIds(CurrentUserId(authentication));

    static Response WorkspaceNotFound() => Response.Json(new { error = "Workspace not found" }, StatusCode.NotFound);

    static Response ItemNotFound() => Response.Json(new { error = "Agenda item not found" }, StatusCode.NotFound);

    static Response ParticipantsRefused() => Response.Json(new { error = "Every participant must be a member of the workspace" }, StatusCode.UnprocessableContent);
}
