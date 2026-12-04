using App.Domain.LiveHandlers;
using App.Mcp;
using App.Middlewares;
using App.Models;
using App.Requests;
using App.Resources;
using App.Sandbox;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class LiveHandlerController(
    Authentication authentication,
    LiveHandlerService handlers,
    LiveHandlerRunner runner,
    LiveHandlerResource resource,
    LiveHandlerDetailResource detailResource,
    LiveHandlerVersionResource versionResource,
    LiveHandlerVersionDetailResource versionDetailResource,
    LiveHandlerRunResource runResource,
    LiveHandlerRunDetailResource runDetailResource) : Controller
{
    public override void Routes(Router router) =>
        router.Group("/api/live-handlers", [typeof(IsAuthenticated)], routes: [
            Route.Get("/", List),
            Route.Post("/", Create),
            Route.Put("/order", Reorder),
            Route.Get("/sandbox", Sandbox),
            Route.Get("/{int:handler}", Read),
            Route.Put("/{int:handler}", Update),
            Route.Delete("/{int:handler}", Delete),
            Route.Get("/{int:handler}/versions", ListVersions),
            Route.Get("/{int:handler}/versions/{int:version}", ReadVersion),
            Route.Post("/{int:handler}/versions/{int:version}/restore", RestoreVersion),
            Route.Get("/{int:handler}/runs", ListRuns),
            Route.Post("/{int:handler}/runs", Run),
            Route.Get("/{int:handler}/runs/{int:run}", ReadRun),
        ]);

    [Endpoint("List live handlers", Description = "The live handlers of the user in the current workspace, in the order they run for an event, without their source: `get_live_handler` gives it. `last_run` is the status of the latest run", OperationId = "listLiveHandlers")]
    [ResourceResponse(typeof(LiveHandlerResource), IsArray = true, Description = "The live handlers")]
    [McpTool("list_live_handlers")]
    public async Task<object> List(Request request) =>
        resource.Of(await handlers.HandlersOf(await CurrentWorkspaceId(), CurrentUserId(authentication)));

    [Endpoint("Create live handler", Description = "Adds a live handler, run by Tower in a sandbox for each event of the current workspace matching `listen` (patterns with * and ?). `language` is `json`: `source` is a HandlerJSON object of event patterns, as the `handlers` section of a connector (a command, a list of commands, or {run, response, next}); or `python`: `source` is a script reading the event on its standard input, with `config` (a JSON object) in it, and the `tower` module to read the workspace (`tower.call(tool, **arguments)` calls the read tools of this server) and send next events (`tower.emit(type, payload)`). It runs after the other handlers of the user. Try it with `run_live_handler`", OperationId = "createLiveHandler")]
    [ResourceResponse(typeof(LiveHandlerDetailResource), Status = StatusCode.Created, Description = "The live handler")]
    [RawResponse(Status = StatusCode.UnprocessableContent, Json = """{"error": "\"deploy.*\" must run a command or a list of 1 to 10 commands"}""", Description = "An invalid field, a HandlerJSON source the connector engine would refuse, or too many handlers")]
    [McpTool("create_live_handler", write: true)]
    public async Task<Response> Create(LiveHandlerRequest request)
    {
        var workspace = await CurrentWorkspaceId();
        var user = CurrentUserId(authentication);
        if (await handlers.CountOf(workspace, user) >= LiveHandlerService.MaxHandlers)
            return Refused($"A user has {LiveHandlerService.MaxHandlers} live handlers at most in a workspace");

        var content = request.Content();
        if (content.SourceError() is { } error)
            return Refused(error);

        var handler = await handlers.Create(workspace, user, content, request.Validated<bool?>("enabled") ?? true);
        return Response.Json(detailResource.Of(handler), StatusCode.Created);
    }

    [Endpoint("Live handler sandbox", Description = "Whether this server runs live handlers: without the sandbox, they can be written but never run", OperationId = "getLiveHandlerSandbox")]
    [RawResponse(Json = """{"enabled": true}""", Description = "enabled is false while SANDBOX_TOKEN is empty")]
    public object Sandbox(Request request) => new { enabled = SandboxConfiguration.Resolve().IsEnabled };

    [Endpoint("Reorder live handlers", Description = "Sets the order the live handlers of the user run in for an event: `handlers` lists the ids of every one of them, first to run first", OperationId = "reorderLiveHandlers")]
    [ResourceResponse(typeof(LiveHandlerResource), IsArray = true, Description = "The live handlers, in their new order")]
    [RawResponse(Status = StatusCode.UnprocessableContent, Json = """{"error": "handlers must list every live handler of the user once"}""", Description = "The list misses a handler, repeats one, or names another")]
    [McpTool("reorder_live_handlers", write: true)]
    public async Task<object> Reorder(LiveHandlerOrderRequest request)
    {
        var workspace = await CurrentWorkspaceId();
        var user = CurrentUserId(authentication);
        if (!await handlers.Reorder(workspace, user, request.Order()))
            return Refused("handlers must list every live handler of the user once");

        return resource.Of(await handlers.HandlersOf(workspace, user));
    }

    [Endpoint("Get live handler", Description = "A live handler of the user, with its `source` and its `config`", OperationId = "getLiveHandler")]
    [ResourceResponse(typeof(LiveHandlerDetailResource), Description = "The live handler")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Live handler not found"}""", Description = "No such live handler of the user in the current workspace")]
    [McpTool("get_live_handler")]
    public async Task<object> Read(Request request, long handler) =>
        await FindHandler(handler) is { } found ? detailResource.Of(found) : HandlerNotFound();

    [Endpoint("Update live handler", Description = "Changes the fields given, the others are kept. A change of `name`, `language`, `source`, `config` or `listen` makes a new version, applied to the next event; `enabled` pauses or resumes the handler. `list_live_handler_versions` lists the previous versions", OperationId = "updateLiveHandler")]
    [ResourceResponse(typeof(LiveHandlerDetailResource), Description = "The live handler")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Live handler not found"}""", Description = "No such live handler of the user in the current workspace")]
    [RawResponse(Status = StatusCode.UnprocessableContent, Json = """{"error": "the source is not valid JSON: 'x' is an invalid start of a value"}""", Description = "An invalid field, or a HandlerJSON source the connector engine would refuse")]
    [McpTool("update_live_handler", write: true)]
    public async Task<object> Update(UpdateLiveHandlerRequest request, long handler)
    {
        if (await FindHandler(handler) is not { } found)
            return HandlerNotFound();

        var content = request.Apply(LiveHandlerService.ContentOf(found));
        if (content.SourceError() is { } error)
            return Refused(error);

        return detailResource.Of(await handlers.Update(found, content, request.Validated<bool?>("enabled")));
    }

    [Endpoint("Delete live handler", Description = "Deletes a live handler of the user, with its versions and its runs", OperationId = "deleteLiveHandler")]
    [NoContentResponse("The live handler is deleted")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Live handler not found"}""", Description = "No such live handler of the user in the current workspace")]
    public async Task<Response> Delete(Request request, long handler)
    {
        if (await FindHandler(handler) is not { } found)
            return HandlerNotFound();

        await handlers.Delete(found);
        return Response.NoContent();
    }

    [Endpoint("List live handler versions", Description = "The versions of a live handler, newest first, without their source: `get_live_handler_version` gives it. `origin` is `mcp` for a version written by an agent", OperationId = "listLiveHandlerVersions")]
    [ResourceResponse(typeof(LiveHandlerVersionResource), IsArray = true, Description = "The versions")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Live handler not found"}""", Description = "No such live handler of the user in the current workspace")]
    [McpTool("list_live_handler_versions")]
    public async Task<object> ListVersions(Request request, long handler) =>
        await FindHandler(handler) is { } found ? versionResource.Of(await handlers.VersionsOf(found)) : HandlerNotFound();

    [Endpoint("Get live handler version", Description = "One version of a live handler, with its `source` and its `config`", OperationId = "getLiveHandlerVersion")]
    [ResourceResponse(typeof(LiveHandlerVersionDetailResource), Description = "The version")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Version not found"}""", Description = "No such live handler of the user, or no such version of it")]
    [McpTool("get_live_handler_version")]
    public async Task<object> ReadVersion(Request request, long handler, long version) =>
        await FindVersion(handler, version) is { Version: { } found } ? versionDetailResource.Of(found) : VersionNotFound();

    [Endpoint("Restore live handler version", Description = "Makes a former version the current one, as a new version: nothing is lost", OperationId = "restoreLiveHandlerVersion")]
    [ResourceResponse(typeof(LiveHandlerDetailResource), Description = "The live handler")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Version not found"}""", Description = "No such live handler of the user, or no such version of it")]
    [McpTool("restore_live_handler_version", write: true)]
    public async Task<object> RestoreVersion(Request request, long handler, long version) =>
        await FindVersion(handler, version) is ({ } found, { } foundVersion)
            ? detailResource.Of(await handlers.Restore(found, foundVersion))
            : VersionNotFound();

    [Endpoint("List live handler runs", Description = "The runs of a live handler, newest first, 50 at a time: `before` (a run id) reads the next page, `status` keeps one status (succeeded, failed, timeout, killed, unavailable). Outputs are cut to 300 characters: `get_live_handler_run` gives them whole", OperationId = "listLiveHandlerRuns")]
    [ResourceResponse(typeof(LiveHandlerRunResource), IsArray = true, Description = "The runs")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Live handler not found"}""", Description = "No such live handler of the user in the current workspace")]
    [McpTool("list_live_handler_runs")]
    public async Task<object> ListRuns(LiveHandlerRunsRequest request, long handler)
    {
        if (await FindHandler(handler) is not { } found)
            return HandlerNotFound();

        return runResource.Of(await handlers.RunsOf(found, request.Validated<long?>("before"), request.Validated<string?>("status")));
    }

    [Endpoint("Get live handler run", Description = "One run of a live handler: its whole `output` (standard output, or the response of HandlerJSON), its `errors` (standard error) and the `next` events it sent", OperationId = "getLiveHandlerRun")]
    [ResourceResponse(typeof(LiveHandlerRunDetailResource), Description = "The run")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Run not found"}""", Description = "No such live handler of the user, or no such run of it")]
    [McpTool("get_live_handler_run")]
    public async Task<object> ReadRun(Request request, long handler, long run)
    {
        var found = await FindHandler(handler);
        return found is not null && await handlers.FindRun(found, run) is { } foundRun
            ? runDetailResource.Of(foundRun)
            : Response.Json(new { error = "Run not found" }, StatusCode.NotFound);
    }

    [Endpoint("Run live handler", Description = "Runs a live handler once, now, with an event of your choice (`type`, `payload`), even when it is paused or does not listen to that type: nothing is sent to the devices, and its next events are reported in the run without being sent. Answers when the run ends, a minute at most", OperationId = "runLiveHandler")]
    [ResourceResponse(typeof(LiveHandlerRunDetailResource), Status = StatusCode.Created, Description = "The run")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Live handler not found"}""", Description = "No such live handler of the user in the current workspace")]
    [RawResponse(Status = StatusCode.Conflict, Json = """{"error": "Another run of your live handlers is in progress, try again"}""", Description = "A handler of the user is already running")]
    [McpTool("run_live_handler", write: true)]
    public async Task<Response> Run(RunLiveHandlerRequest request, long handler)
    {
        if (await FindHandler(handler) is not { } found)
            return HandlerNotFound();

        try
        {
            var run = await runner.RunManually(found, request.Validated<string>("type")!, request.Payload());
            return Response.Json(runDetailResource.Of(run), StatusCode.Created);
        }
        catch (SandboxBusy)
        {
            return Response.Json(new { error = "Another run of your live handlers is in progress, try again" }, StatusCode.Conflict);
        }
    }

    async Task<LiveHandler?> FindHandler(long handler) =>
        await handlers.Find(await CurrentWorkspaceId(), CurrentUserId(authentication), handler);

    async Task<(LiveHandler? Handler, LiveHandlerVersion? Version)> FindVersion(long handler, long version)
    {
        var found = await FindHandler(handler);
        return (found, found is null ? null : await handlers.FindVersion(found, version));
    }

    static Response HandlerNotFound() => Response.Json(new { error = "Live handler not found" }, StatusCode.NotFound);

    static Response VersionNotFound() => Response.Json(new { error = "Version not found" }, StatusCode.NotFound);

    static Response Refused(string error) => Response.Json(new { error }, StatusCode.UnprocessableContent);
}
