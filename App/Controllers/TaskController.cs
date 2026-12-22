using App.Domain.Diagrams;
using App.Domain.Documentation;
using App.Domain.Tasks;
using App.Domain.Tasks.Notes;
using App.Infrastructure.Favicons;
using App.Infrastructure.Mcp;
using App.Middlewares;
using App.Models;
using App.Requests.Tasks;
using App.Resources;
using Cube.Data;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class TaskController(
    Authentication authentication,
    TaskService tasks,
    TaskNotesParser notesParser,
    TaskTimelineService timeline,
    DocumentationService documentation,
    DiagramService diagrams,
    FaviconService favicons,
    DateTimeConfiguration dates,
    TaskResource taskResource,
    TaskHistoryResource historyResource,
    SprintResource sprintResource,
    SprintLinkResource linkResource,
    SprintDocPageResource docPageResource,
    SprintDiagramResource diagramResource) : Controller
{
    public override void Routes(Router router)
    {
        router.Group(
            "/api",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Get("/tasks", List),
                Route.Get("/tasks/timeline", Timeline),
                Route.Post("/tasks", Create),
                Route.Post("/tasks/notes/preview", PreviewNotes),
                Route.Post("/tasks/notes", CreateFromNotes),
                Route.Put("/tasks/{int:task}", Update),
                Route.Put("/tasks/{int:task}/move", Move),
                Route.Get("/tasks/{int:task}/history", History),
                Route.Get("/sprints", ListSprints),
                Route.Post("/sprints", CreateSprint),
                Route.Post("/sprints/{int:sprint}/open", OpenSprint),
                Route.Post("/sprints/{int:sprint}/close", CloseSprint),
                Route.Post("/sprints/{int:sprint}/links", AddSprintLink),
                Route.Put("/sprints/links/{int:link}", UpdateSprintLink),
                Route.Delete("/sprints/links/{int:link}", RemoveSprintLink),
                Route.Get("/sprints/links/{int:link}/icon", SprintLinkIcon),
                Route.Post("/sprints/{int:sprint}/doc-pages", AddSprintDocPage),
                Route.Delete("/sprints/doc-pages/{int:link}", RemoveSprintDocPage),
                Route.Post("/sprints/{int:sprint}/diagrams", AddSprintDiagram),
                Route.Delete("/sprints/diagrams/{int:link}", RemoveSprintDiagram),
            ]);
    }


    [Endpoint(
        "List tasks",
        Description = "Every task of the current workspace, in their order, with their link when they have one",
        OperationId = "listTasks")]
    [ResourceResponse(
        typeof(TaskResource),
        With = ["_jira_issue"],
        IsArray = true,
        Description = "The tasks")]
    [McpTool("list_tasks")]
    public async Task<object> List(Request request) =>
        taskResource.Of(await tasks.ListTasks(await CurrentWorkspaceId()));


    [Endpoint(
        "Task timeline",
        Description = "The tasks worked on between two days, both included (92 days at most) : in progress at some point of the period, or finished during it. Statuses fall in three categories : `todo`, `in_progress`, `done` (done and cancelled). Each task has `created_at`, `started_at` (when it first left todo, null if it never did), `ended_at` (when it was done or cancelled, null while it is open), `initial_category` (its category at the start of the period) and its status changes during the period in `changes`, with their categories. Status changes are kept 31 days : an older task is placed by its creation and its completion only. Oldest start first",
        OperationId = "getTaskTimeline")]
    [RawResponse(
        Json = """[{"id": 12, "title": "Prepare the demo", "status": "done", "status_category": "done", "sprint": 3, "sprint_name": "Sprint 3", "jira_issue": null, "link": null, "created_at": "2026-10-20T15:00:00+01:00", "started_at": "2026-11-02T09:12:00+01:00", "ended_at": "2026-11-05T17:40:00+01:00", "initial_category": "todo", "changes": [{"at": "2026-11-02T09:12:00+01:00", "from": "todo", "to": "in_progress", "from_category": "todo", "to_category": "in_progress"}]}]""",
        Description = "The tasks of the period")]
    [RawResponse(
        Status = StatusCode.Unauthorized,
        Json = """{"error": "Authentication required"}""",
        Description = "No active session")]
    [McpTool("get_task_timeline")]
    public async Task<IReadOnlyList<object>> Timeline(TimelineRequest request) =>
        await timeline.Timeline(await CurrentWorkspaceId(), request.Start(dates), request.End(dates));


    [Endpoint(
        "Create task",
        Description = "Adds a task at the end of the backlog or of a sprint, optionally with a single http(s) link to a page it is about",
        OperationId = "createTask")]
    [ResourceResponse(
        typeof(TaskResource),
        With = ["_jira_issue"],
        Status = StatusCode.Created,
        Description = "The task")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "This sprint cannot receive tasks"}""",
        Description = "Unknown or closed sprint, or an invalid field")]
    [McpTool("create_task", write: true)]
    public async Task<Response> Create(CreateTaskRequest request)
    {
        var task = await tasks.CreateTask(
            await CurrentWorkspaceId(),
            CurrentUserId(authentication),
            request.Validated<string>("title")!,
            request.Validated<string>("description") ?? "",
            request.Validated<long?>("sprint"),
            link: request.Validated<string>("link"));

        return task is null ? InvalidMove() : Response.Json(await TaskOutput(task), StatusCode.Created);
    }


    [Endpoint(
        "Preview tasks from notes",
        Description = "Reads meeting notes and answers the tasks they describe and their errors by line, without creating anything. A line without indentation is a task title, the indented lines below it are its description (their common indentation removed), a line starting with // is ignored. At most 50 tasks",
        OperationId = "previewTaskNotes")]
    [RawResponse(
        Json = """{"tasks": [{"line": 1, "title": "Prepare the demo", "description": "- slides\n- dataset"}], "errors": [{"line": 4, "error": "title_too_long"}]}""",
        Description = "The tasks found, and the errors (title_too_long, description_too_long, description_without_task, too_many_tasks)")]
    [McpTool("preview_task_notes")]
    public object PreviewNotes(TaskNotesRequest request) =>
        notesParser.Parse(request.Validated<string>("text")!).ToOutput();


    [Endpoint(
        "Create tasks from notes",
        Description = "Creates every task described by meeting notes (same syntax as previewTaskNotes) at the end of the backlog or of a sprint, all or none : notes with an error or without any task create nothing",
        OperationId = "createTaskNotes")]
    [ResourceResponse(
        typeof(TaskResource),
        With = ["_jira_issue"],
        IsArray = true,
        Status = StatusCode.Created,
        Description = "The tasks, in the order of the notes")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "Invalid notes", "tasks": [], "errors": [{"line": 1, "error": "description_without_task"}]}""",
        Description = "Notes with an error or without any task, an unknown or closed sprint")]
    [McpTool("create_tasks_from_notes", write: true)]
    public async Task<Response> CreateFromNotes(CreateTaskNotesRequest request)
    {
        var notes = notesParser.Parse(request.Validated<string>("text")!);
        if (!notes.IsCreatable)
            return Response.Json(notes.ToRefusal(), StatusCode.UnprocessableContent);

        var created = await tasks.CreateTasks(
            await CurrentWorkspaceId(),
            CurrentUserId(authentication),
            notes.Tasks,
            request.Validated<long?>("sprint"));

        return created is null ? InvalidMove() : Response.Json(await TaskOutputs(created), StatusCode.Created);
    }


    [Endpoint(
        "Update task",
        Description = "Changes the title, the description and the link of a task. A left out link is kept, a null link is removed",
        OperationId = "updateTask")]
    [ResourceResponse(
        typeof(TaskResource),
        With = ["_jira_issue"],
        Description = "The task")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Task not found"}""",
        Description = "No such task in the current workspace")]
    [McpTool("update_task", write: true)]
    public async Task<object> Update(TaskContentRequest request, long task)
    {
        if (await tasks.FindTask(await CurrentWorkspaceId(), task) is not { } found)
            return TaskNotFound();

        var validated = (IReadOnlyDictionary<string, object?>)request.Validated()!;
        var link = validated.ContainsKey("link") ? request.Validated<string>("link") : found.Link;
        await tasks.UpdateTask(
            found,
            CurrentUserId(authentication),
            request.Validated<string>("title")!,
            request.Validated<string>("description") ?? "",
            link);

        return await TaskOutput(found);
    }


    [Endpoint(
        "Move task",
        Description = "Changes the status and the sprint of a task, and optionally the order of its destination list",
        OperationId = "moveTask")]
    [ResourceResponse(
        typeof(TaskResource),
        With = ["_jira_issue"],
        Description = "The task")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Task not found"}""",
        Description = "No such task in the current workspace")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "This sprint cannot receive tasks"}""",
        Description = "Unknown or closed sprint, or an invalid order")]
    [McpTool("move_task", write: true)]
    public async Task<object> Move(MoveTaskRequest request, long task)
    {
        if (await tasks.FindTask(await CurrentWorkspaceId(), task) is not { } found)
            return TaskNotFound();

        var ordered = request.Validated<IEnumerable<object?>>("ordered")
            ?.Cast<long>()
            .ToList();
        var moved = await tasks.MoveTask(
            found,
            CurrentUserId(authentication),
            request.Validated<long?>("sprint"),
            request.Validated<string>("status")!,
            ordered);

        return moved is null ? InvalidMove() : await TaskOutput(moved);
    }


    [Endpoint(
        "List task history",
        Description = "What happened to a task and who did it, newest first",
        OperationId = "listTaskHistory")]
    [ResourceResponse(
        typeof(TaskHistoryResource),
        IsArray = true,
        Description = "The history lines of this task")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Task not found"}""",
        Description = "No such task in the current workspace")]
    [McpTool("list_task_history")]
    public async Task<object> History(Request request, long task) =>
        await tasks.FindTask(await CurrentWorkspaceId(), task) is { } found
            ? historyResource.Of(await tasks.HistoryOf(found))
            : TaskNotFound();


    [Endpoint(
        "List sprints",
        Description = "The sprints of the current workspace, oldest first, with their links, their documentation pages and their diagrams (open one with getDiagram)",
        OperationId = "listSprints")]
    [ResourceResponse(
        typeof(SprintResource),
        With = ["links", "docPages._page", "diagrams._diagram"],
        IsArray = true,
        Description = "The sprints")]
    [McpTool("list_sprints")]
    public async Task<object> ListSprints(Request request) =>
        sprintResource.Of(await tasks.ListSprints(await CurrentWorkspaceId()));


    [Endpoint(
        "Create sprint",
        Description = "Plans a new sprint in the current workspace",
        OperationId = "createSprint")]
    [ResourceResponse(
        typeof(SprintResource),
        With = ["links", "docPages._page", "diagrams._diagram"],
        Status = StatusCode.Created,
        Description = "The sprint")]
    public async Task<Response> CreateSprint(CreateSprintRequest request)
    {
        var sprint = await tasks.CreateSprint(
            await CurrentWorkspaceId(),
            CurrentUserId(authentication),
            request.Validated<string>("name")!);

        return Response.Json(await SprintOutput(sprint), StatusCode.Created);
    }


    [Endpoint(
        "Open sprint",
        Description = "Makes a sprint active, alongside the other active sprints of the current workspace",
        OperationId = "openSprint")]
    [ResourceResponse(
        typeof(SprintResource),
        With = ["links", "docPages._page", "diagrams._diagram"],
        Description = "The sprint")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Sprint not found"}""",
        Description = "No such sprint in the current workspace")]
    public async Task<object> OpenSprint(Request request, long sprint)
    {
        if (await tasks.FindSprint(await CurrentWorkspaceId(), sprint) is not { } found)
            return SprintNotFound();

        await tasks.OpenSprint(found, CurrentUserId(authentication));

        return await SprintOutput(found);
    }


    [Endpoint(
        "Close sprint",
        Description = "Marks an active sprint as finished. Its tasks stay where they are",
        OperationId = "closeSprint")]
    [ResourceResponse(
        typeof(SprintResource),
        With = ["links", "docPages._page", "diagrams._diagram"],
        Description = "The sprint")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Sprint not found"}""",
        Description = "No such sprint in the current workspace")]
    [RawResponse(
        Status = StatusCode.Conflict,
        Json = """{"error": "This sprint is not active"}""",
        Description = "Only an active sprint can be closed")]
    public async Task<object> CloseSprint(Request request, long sprint)
    {
        if (await tasks.FindSprint(await CurrentWorkspaceId(), sprint) is not { } found)
            return SprintNotFound();

        return await tasks.CloseSprint(found, CurrentUserId(authentication))
            ? await SprintOutput(found)
            : Response.Json(new { error = "This sprint is not active" }, StatusCode.Conflict);
    }


    [Endpoint(
        "Add sprint link",
        Description = "Adds a handy link to a sprint that is not closed : a page the team opens during the whole sprint (board, mockup, document). Without label, the link shows its address",
        OperationId = "addSprintLink")]
    [ResourceResponse(
        typeof(SprintLinkResource),
        Status = StatusCode.Created,
        Description = "The link")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Sprint not found"}""",
        Description = "No such sprint in the current workspace")]
    [RawResponse(
        Status = StatusCode.Conflict,
        Json = """{"error": "This sprint is closed"}""",
        Description = "The links of a closed sprint no longer change")]
    [McpTool("add_sprint_link", write: true)]
    public async Task<Response> AddSprintLink(SaveSprintLinkRequest request, long sprint)
    {
        if (await tasks.FindSprint(await CurrentWorkspaceId(), sprint) is not { } found)
            return SprintNotFound();

        var link = await tasks.AddLink(
            found,
            CurrentUserId(authentication),
            request.Validated<string>("url")!,
            request.Label());

        return link is null ? SprintClosed() : Response.Json(linkResource.Of(link), StatusCode.Created);
    }


    [Endpoint(
        "Update sprint link",
        Description = "Changes the address and the label of a link of a sprint that is not closed",
        OperationId = "updateSprintLink")]
    [ResourceResponse(
        typeof(SprintLinkResource),
        Description = "The link")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Link not found"}""",
        Description = "No such link in the current workspace")]
    [RawResponse(
        Status = StatusCode.Conflict,
        Json = """{"error": "This sprint is closed"}""",
        Description = "The links of a closed sprint no longer change")]
    public async Task<object> UpdateSprintLink(SaveSprintLinkRequest request, long link)
    {
        if (await tasks.FindLink(await CurrentWorkspaceId(), link) is not { } found)
            return LinkNotFound();

        return await tasks.UpdateLink(
            found,
            CurrentUserId(authentication),
            request.Validated<string>("url")!,
            request.Label())
            ? linkResource.Of(found)
            : SprintClosed();
    }


    [Endpoint(
        "Remove sprint link",
        Description = "Removes a link from a sprint that is not closed",
        OperationId = "removeSprintLink")]
    [NoContentResponse("The link is removed")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Link not found"}""",
        Description = "No such link in the current workspace")]
    [RawResponse(
        Status = StatusCode.Conflict,
        Json = """{"error": "This sprint is closed"}""",
        Description = "The links of a closed sprint no longer change")]
    public async Task<Response> RemoveSprintLink(Request request, long link)
    {
        if (await tasks.FindLink(await CurrentWorkspaceId(), link) is not { } found)
            return LinkNotFound();

        return await tasks.RemoveLink(found, CurrentUserId(authentication)) ? Response.NoContent() : SprintClosed();
    }


    [Endpoint(
        "Get sprint link icon",
        Description = "The favicon of the site a link points to, read once a month by Tower. A 404 when the site has none or cannot be reached",
        OperationId = "getSprintLinkIcon")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Icon not found"}""",
        Description = "No such link, or no icon for its site")]
    public async Task<Response> SprintLinkIcon(Request request, long link)
    {
        if (await tasks.FindLink(await CurrentWorkspaceId(), link) is not { } found
            || await favicons.Of(found.Url) is not { } favicon)
            return Response.Json(new { error = "Icon not found" }, StatusCode.NotFound);

        return Response.File(favicon.File!)
            .WithHeaders(
                new Dictionary<string, string>
                {
                    ["Content-Type"] = favicon.Type,
                    ["Cache-Control"] = "private, max-age=86400",
                    ["X-Content-Type-Options"] = "nosniff",
                    // An SVG icon opened on its own must not run what it carries
                    ["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; sandbox",
                });
    }


    [Endpoint(
        "Add sprint documentation page",
        Description = "Links a page of the documentation (an id from listDocPages) to a sprint that is not closed : the team opens it, with its sub-pages, from the sprint. A page already linked to the sprint is answered as is",
        OperationId = "addSprintDocPage")]
    [ResourceResponse(
        typeof(SprintDocPageResource),
        With = ["_page"],
        Status = StatusCode.Created,
        Description = "The link to the page")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Sprint not found"}""",
        Description = "No such sprint in the current workspace")]
    [RawResponse(
        Status = StatusCode.Conflict,
        Json = """{"error": "This sprint is closed"}""",
        Description = "The links of a closed sprint no longer change")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "Page not found"}""",
        Description = "No such page in the documentation of the current workspace")]
    [McpTool("add_sprint_doc_page", write: true)]
    public async Task<Response> AddSprintDocPage(AddSprintDocPageRequest request, long sprint)
    {
        if (await tasks.FindSprint(await CurrentWorkspaceId(), sprint) is not { } found)
            return SprintNotFound();
        if (await documentation.FindPage(await CurrentWorkspaceId(), request.Validated<long>("page")) is not { } page)
            return Response.Json(new { error = "Page not found" }, StatusCode.UnprocessableContent);

        if (await tasks.AddDocPage(found, CurrentUserId(authentication), page) is not { } link)
            return SprintClosed();

        await link.LoadAsync(["_page"]);
        return Response.Json(docPageResource.Of(link), StatusCode.Created);
    }


    [Endpoint(
        "Remove sprint documentation page",
        Description = "Unlinks a page of the documentation from a sprint that is not closed. The page itself stays",
        OperationId = "removeSprintDocPage")]
    [NoContentResponse("The page is unlinked")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Link not found"}""",
        Description = "No such link in the current workspace")]
    [RawResponse(
        Status = StatusCode.Conflict,
        Json = """{"error": "This sprint is closed"}""",
        Description = "The links of a closed sprint no longer change")]
    public async Task<Response> RemoveSprintDocPage(Request request, long link)
    {
        if (await tasks.FindDocPageLink(await CurrentWorkspaceId(), link) is not { } found)
            return LinkNotFound();

        return await tasks.RemoveDocPage(found, CurrentUserId(authentication)) ? Response.NoContent() : SprintClosed();
    }


    [Endpoint(
        "Add sprint diagram",
        Description = "Links a diagram (an id from listDiagrams) to a sprint that is not closed : the team opens it from the sprint, and an agent reading the sprint finds it there. A diagram already linked to the sprint is answered as is",
        OperationId = "addSprintDiagram")]
    [ResourceResponse(
        typeof(SprintDiagramResource),
        With = ["_diagram"],
        Status = StatusCode.Created,
        Description = "The link to the diagram")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Sprint not found"}""",
        Description = "No such sprint in the current workspace")]
    [RawResponse(
        Status = StatusCode.Conflict,
        Json = """{"error": "This sprint is closed"}""",
        Description = "The links of a closed sprint no longer change")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "Diagram not found"}""",
        Description = "No such diagram in the current workspace")]
    [McpTool("add_sprint_diagram", write: true)]
    public async Task<Response> AddSprintDiagram(AddSprintDiagramRequest request, long sprint)
    {
        if (await tasks.FindSprint(await CurrentWorkspaceId(), sprint) is not { } found)
            return SprintNotFound();
        if (await diagrams.Find(await CurrentWorkspaceId(), request.Validated<long>("diagram")) is not { } diagram)
            return Response.Json(new { error = "Diagram not found" }, StatusCode.UnprocessableContent);

        if (await tasks.AddDiagram(found, CurrentUserId(authentication), diagram) is not { } link)
            return SprintClosed();

        await link.LoadAsync(["_diagram"]);
        return Response.Json(diagramResource.Of(link), StatusCode.Created);
    }


    [Endpoint(
        "Remove sprint diagram",
        Description = "Unlinks a diagram from a sprint that is not closed. The diagram itself stays",
        OperationId = "removeSprintDiagram")]
    [NoContentResponse("The diagram is unlinked")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Link not found"}""",
        Description = "No such link in the current workspace")]
    [RawResponse(
        Status = StatusCode.Conflict,
        Json = """{"error": "This sprint is closed"}""",
        Description = "The links of a closed sprint no longer change")]
    public async Task<Response> RemoveSprintDiagram(Request request, long link)
    {
        if (await tasks.FindDiagramLink(await CurrentWorkspaceId(), link) is not { } found)
            return LinkNotFound();

        return await tasks.RemoveDiagram(found, CurrentUserId(authentication)) ? Response.NoContent() : SprintClosed();
    }


    async Task<object> TaskOutput(TaskModel task) => taskResource.Of(await task.LoadAsync(TaskService.TaskRelations));


    async Task<object> TaskOutputs(IReadOnlyList<TaskModel> created)
    {
        foreach (var task in created)
            await task.LoadAsync(TaskService.TaskRelations);
        return taskResource.Of(created);
    }


    async Task<object> SprintOutput(Sprint sprint) =>
        sprintResource.Of(await sprint.LoadAsync(TaskService.SprintRelations));


    static Response InvalidMove() =>
        Response.Json(
            new { error = "This sprint cannot receive tasks" },
            StatusCode.UnprocessableContent);


    static Response TaskNotFound() => Response.Json(new { error = "Task not found" }, StatusCode.NotFound);


    static Response SprintNotFound() => Response.Json(new { error = "Sprint not found" }, StatusCode.NotFound);


    static Response LinkNotFound() => Response.Json(new { error = "Link not found" }, StatusCode.NotFound);


    static Response SprintClosed() => Response.Json(new { error = "This sprint is closed" }, StatusCode.Conflict);
}
