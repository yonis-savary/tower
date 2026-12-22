using App.Domain.Flows;
using App.Domain.Flows.Nodes;
using App.Helpers;
using App.Infrastructure.Mcp;
using App.Middlewares;
using App.Models;
using App.Queues;
using App.Requests.Flows;
using App.Resources;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class FlowController(
    Authentication authentication,
    FlowService flows,
    FlowSecretService secrets,
    FlowRunner runner,
    FlowResource resource,
    FlowDetailResource detailResource,
    FlowRunResource runResource) : Controller
{
    public override void Routes(Router router)
    {
        router.Group(
            "/api/flows",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Get("/", List),
                Route.Post("/", Create),
                Route.Get("/catalog", Catalog),
                Route.Post("/import", Import),
                Route.Get("/{int:flow}", Read),
                Route.Put("/{int:flow}", Update),
                Route.Delete("/{int:flow}", Delete),
                Route.Post("/{int:flow}/duplicate", Duplicate),
                Route.Get("/{int:flow}/export", Export),
                Route.Get("/{int:flow}/runs", ListRuns),
                Route.Post("/{int:flow}/runs", Run),
                Route.Delete("/{int:flow}/runs", ClearRuns),
                Route.Delete("/{int:flow}/runs/{int:run}", DeleteRun),
            ]);

        router.AddRoutes(Route.Post("/api/flow-hooks/{key}", Receive), Route.Get("/api/flow-hooks/{key}", Receive));
    }


    [Endpoint(
        "List flows",
        Description = "The flows of the current workspace, by name, without their graph: a private flow is listed to its author alone. `listen` holds the event patterns of their triggers, `last_run` the status of the latest run",
        OperationId = "listFlows")]
    [ResourceResponse(
        typeof(FlowResource),
        IsArray = true,
        Description = "The flows")]
    [McpTool("list_flows")]
    public async Task<object> List(Request request) =>
        resource.Of(await flows.FlowsOf(await CurrentWorkspaceId(), CurrentUserId(authentication)));


    [Endpoint(
        "Flow node catalog",
        Description = "Every kind of node a flow graph may hold, with its pins: `exec` pins carry the run, data pins (`text`, `boolean`, `number`, `json`) carry values. A pin that is not `connectable` is a setting, given inline only, and a pin that is not `inline` takes its value from an edge only; a `secret` setting names a secret of the flow or of the workspace",
        OperationId = "getFlowCatalog")]
    [RawResponse(
        Json = """[{"type": "flow.branch", "category": "control", "inputs": [{"name": "exec", "type": "exec", "default": null, "connectable": true, "options": null}, {"name": "condition", "type": "boolean", "default": false, "connectable": true, "options": null}], "outputs": [{"name": "true", "type": "exec", "default": null, "connectable": true, "options": null}]}]""",
        Description = "The node kinds, by type")]
    [McpTool("get_flow_catalog")]
    public object Catalog(Request request) =>
        FlowNodeType.Catalog.Select(type => new
        {
            type = type.Type,
            category = type.Category.ToString().ToLowerInvariant(),
            title = type.Title,
            description = type.Description,
            inputs = type.Inputs.Select(PinOf),
            outputs = type.Outputs.Select(PinOf),
        });


    [Endpoint(
        "Create flow",
        Description = "Adds a flow to the current workspace: `graph` is a JSON document `{nodes: [{id, type, position, inputs, comment, debug}], edges: [{source, source_pin, target, target_pin}], variables: [{name, type, value}]}` of nodes from the catalog, `comment` being optional text the editor shows and `debug` an optional boolean: a node in debug writes in each run a line describing what it read and gave, such as `\"hotfix\" == \"main\" → false`. `variables` configure the flow: a `type` of text, number, boolean or json, a fixed `value` that a run never changes, read by the `value.variable` block or written `{var.name}` in an inline value. A `private` flow is seen by its author alone",
        OperationId = "createFlow")]
    [ResourceResponse(
        typeof(FlowDetailResource),
        Status = StatusCode.Created,
        Description = "The flow")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "node n2 has an unknown type, got action.mail"}""",
        Description = "An invalid field or graph, or too many flows")]
    [McpTool("create_flow", write: true)]
    public async Task<Response> Create(FlowRequest request)
    {
        var workspace = await CurrentWorkspaceId();
        if (await flows.CountOf(workspace) >= FlowService.MaxFlows)
            return TooManyFlows();

        var graph = request.Validated<string>("graph")!;
        if (FlowGraphCheck.ProblemOf(graph) is { } problem)
            return Refused(problem);

        var flow = await flows.Create(
            workspace,
            CurrentUserId(authentication),
            request.Validated<string>("name")!,
            graph,
            request.Validated<bool?>("enabled") ?? true,
            request.Validated<bool?>("private") ?? false);
        return Response.Json(detailResource.Of(flow), StatusCode.Created);
    }


    [Endpoint(
        "Get flow",
        Description = "A flow of the current workspace, with its `graph`",
        OperationId = "getFlow")]
    [ResourceResponse(
        typeof(FlowDetailResource),
        Description = "The flow")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Flow not found"}""",
        Description = "No such flow in the current workspace")]
    [McpTool("get_flow")]
    public async Task<object> Read(Request request, long flow) =>
        await FindFlow(flow) is { } found ? detailResource.Of(found) : FlowNotFound();


    [Endpoint(
        "Update flow",
        Description = "Replaces the name, the graph and the state of a flow, applied to the next event. Only its author makes it private or public",
        OperationId = "updateFlow")]
    [ResourceResponse(
        typeof(FlowDetailResource),
        Description = "The flow")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Flow not found"}""",
        Description = "No such flow in the current workspace")]
    [RawResponse(
        Status = StatusCode.Forbidden,
        Json = """{"error": "Only the author of a flow makes it private or public"}""",
        Description = "`private` changes on a flow of another member")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "edge n1.then → n2.exec joins a node the flow does not hold"}""",
        Description = "An invalid field or graph")]
    [McpTool("update_flow", write: true)]
    public async Task<object> Update(FlowRequest request, long flow)
    {
        if (await FindFlow(flow) is not { } found)
            return FlowNotFound();

        var graph = request.Validated<string>("graph")!;
        if (FlowGraphCheck.ProblemOf(graph) is { } problem)
            return Refused(problem);

        var user = CurrentUserId(authentication);
        var isPrivate = request.Validated<bool?>("private") ?? found.Private;
        if (isPrivate != found.Private && found.User != user)
            return Response.Json(
                new { error = "Only the author of a flow makes it private or public" },
                StatusCode.Forbidden);

        var enabled = request.Validated<bool?>("enabled") ?? found.Enabled;
        return detailResource.Of(
            await flows.Update(found, user, request.Validated<string>("name")!, graph, enabled, isPrivate));
    }


    [Endpoint(
        "Delete flow",
        Description = "Deletes a flow of the current workspace with its runs. The events it emitted stay in the history",
        OperationId = "deleteFlow")]
    [NoContentResponse("The flow is deleted")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Flow not found"}""",
        Description = "No such flow in the current workspace")]
    public async Task<Response> Delete(Request request, long flow)
    {
        if (await FindFlow(flow) is not { } found)
            return FlowNotFound();

        await flows.Delete(found, CurrentUserId(authentication));
        return Response.NoContent();
    }


    [Endpoint(
        "Duplicate flow",
        Description = "Copies a flow of the current workspace, paused: its webhook triggers get URLs of their own, its secrets stay with the source. `name` defaults to the name of the source followed by (copy)",
        OperationId = "duplicateFlow")]
    [ResourceResponse(
        typeof(FlowDetailResource),
        Status = StatusCode.Created,
        Description = "The copy")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Flow not found"}""",
        Description = "No such flow in the current workspace")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "A workspace holds 100 flows at most"}""",
        Description = "An invalid name, or too many flows")]
    [McpTool("duplicate_flow", write: true)]
    public async Task<Response> Duplicate(DuplicateFlowRequest request, long flow)
    {
        if (await FindFlow(flow) is not { } found)
            return FlowNotFound();
        if (await flows.CountOf(found.Workspace) >= FlowService.MaxFlows)
            return TooManyFlows();

        var copy = await flows.Duplicate(found, CurrentUserId(authentication), request.Validated<string?>("name"));
        return Response.Json(detailResource.Of(copy), StatusCode.Created);
    }


    [Endpoint(
        "Export flow",
        Description = "The code of a flow, to import it in another workspace or another Tower: the base64 of a JSON document holding its name and graph, without the keys of its webhook triggers nor its secrets",
        OperationId = "exportFlow")]
    [RawResponse(
        Json = """{"code": "eyJ0b3dlcl9mbG93IjoxLCJuYW1lIjoiSG90Zml4ZXMiLCJncmFwaCI6eyJub2RlcyI6W10sImVkZ2VzIjpbXX19"}""",
        Description = "The code of the flow")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Flow not found"}""",
        Description = "No such flow in the current workspace")]
    [McpTool("export_flow")]
    public async Task<object> Export(Request request, long flow) =>
        await FindFlow(flow) is { } found ? new { code = FlowCode.Of(found) } : FlowNotFound();


    [Endpoint(
        "Import flow",
        Description = "Adds to the current workspace, paused, a flow from the code an export gave. `name` replaces the one of the code. The secrets it names are to be created in the flow or the workspace",
        OperationId = "importFlow")]
    [ResourceResponse(
        typeof(FlowDetailResource),
        Status = StatusCode.Created,
        Description = "The imported flow")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "code is not a flow exported by Tower"}""",
        Description = "An invalid code or graph, or too many flows")]
    [McpTool("import_flow", write: true)]
    public async Task<Response> Import(ImportFlowRequest request)
    {
        var workspace = await CurrentWorkspaceId();
        if (await flows.CountOf(workspace) >= FlowService.MaxFlows)
            return TooManyFlows();

        if (FlowCode.Decode(request.Validated<string>("code")!) is not { } code)
            return Refused("code is not a flow exported by Tower");
        if (FlowGraphCheck.ProblemOf(code.Graph) is { } problem)
            return Refused(problem);

        var flow = await flows.Import(
            workspace,
            CurrentUserId(authentication),
            code,
            request.Validated<string?>("name"));
        return Response.Json(detailResource.Of(flow), StatusCode.Created);
    }


    [Endpoint(
        "List flow runs",
        Description = "The latest runs of a flow, newest first, with the steps each went through",
        OperationId = "listFlowRuns")]
    [ResourceResponse(
        typeof(FlowRunResource),
        IsArray = true,
        Description = "The runs")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Flow not found"}""",
        Description = "No such flow in the current workspace")]
    [McpTool("list_flow_runs")]
    public async Task<object> ListRuns(Request request, long flow) =>
        await FindFlow(flow) is { } found ? runResource.Of(await flows.RunsOf(found)) : FlowNotFound();


    [Endpoint(
        "Run flow",
        Description = "Runs the saved graph of a flow once, now, even when it is paused: from the trigger `node` when given (a schedule or a webhook receives `payload`), else from the event triggers listening to `type`. Its actions report what they would do without doing it",
        OperationId = "runFlow")]
    [ResourceResponse(
        typeof(FlowRunResource),
        Status = StatusCode.Created,
        Description = "The run")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Flow not found"}""",
        Description = "No such flow in the current workspace")]
    [McpTool("run_flow", write: true)]
    public async Task<Response> Run(RunFlowRequest request, long flow)
    {
        if (await FindFlow(flow) is not { } found)
            return FlowNotFound();

        var run = await runner.RunManually(
            found,
            await CurrentWorkspace(authentication),
            request.Validated<string>("type")!,
            request.Payload(),
            request.Validated<string?>("node"));
        return Response.Json(runResource.Of(run), StatusCode.Created);
    }


    [Endpoint(
        "Clear flow runs",
        Description = "Deletes every run of a flow. The events they emitted stay in the history",
        OperationId = "clearFlowRuns")]
    [NoContentResponse("The runs are deleted")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Flow not found"}""",
        Description = "No such flow in the current workspace")]
    public async Task<Response> ClearRuns(Request request, long flow)
    {
        if (await FindFlow(flow) is not { } found)
            return FlowNotFound();

        await flows.ClearRuns(found);
        return Response.NoContent();
    }


    [Endpoint(
        "Delete flow run",
        Description = "Deletes one run of a flow. The events it emitted stay in the history",
        OperationId = "deleteFlowRun")]
    [NoContentResponse("The run is deleted")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Run not found"}""",
        Description = "No such flow in the current workspace, or no such run in the flow")]
    public async Task<Response> DeleteRun(Request request, long flow, long run)
    {
        if (await FindFlow(flow) is not { } found)
            return FlowNotFound();
        if (!await flows.DeleteRun(found, run))
            return Response.Json(new { error = "Run not found" }, StatusCode.NotFound);

        return Response.NoContent();
    }


    [Endpoint(
        "Call flow webhook",
        Description = "Starts the flow holding the webhook trigger of this key, by GET or POST. The payload holds the parameters of the query string, then the fields of a JSON object body, which win over them; a body that is not a JSON object comes as `body`. The payload weighs 1 MiB at most. A trigger naming a secret wants it in X-Tower-Secret, or a signature of the body in X-Hub-Signature-256 or X-Hub-Signature (sha256=<HMAC-SHA256>). The flow runs out of the request",
        OperationId = "callFlowHook")]
    [RawResponse(
        Status = StatusCode.Accepted,
        Json = """{"accepted": true}""",
        Description = "The flow is queued")]
    [RawResponse(
        Status = StatusCode.Unauthorized,
        Json = """{"error": "Invalid secret or signature"}""",
        Description = "The trigger names a secret the call does not prove")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Unknown hook"}""",
        Description = "No webhook trigger has this key, or its flow is paused")]
    public async Task<Response> Receive(Request request, string key, FlowQueue queue)
    {
        if (await flows.FindHook(key) is not { } hook || await Flow.FindAsync(hook.Flow) is not { Enabled: true } flow)
            return Response.Json(new { error = "Unknown hook" }, StatusCode.NotFound);
        if (!await IsProven(request, flow, hook))
            return Response.Json(new { error = "Invalid secret or signature" }, StatusCode.Unauthorized);

        var payload = JsonPayload.Of(HookPayload(request));
        if (!WebhookReceived.IsPayload(payload))
            return Response.Json(
                new { error = $"The body must be {WebhookReceived.MaxPayloadBytes} bytes at most" },
                StatusCode.UnprocessableContent);

        await queue.PushAsync(
            new QueuedFlowSignal(
                flow.Workspace,
                FlowSignalKind.Webhook,
                "webhook",
                payload,
                Flow: flow.Id,
                Node: hook.Node));
        return Response.Json(new { accepted = true }, StatusCode.Accepted);
    }


    // A secret that no longer exists refuses every call rather than opening the hook
    async Task<bool> IsProven(Request request, Flow flow, FlowHook hook)
    {
        if (FlowGraph.Parse(flow.Graph).NodeOf(hook.Node) is not { } node
            || FlowNodeType.Find(node.Type)!.SecretNameOf(node) is not { } name)
            return true;

        return await secrets.ValueFor(flow, name) is { } secret && FlowHookProof.Proves(request, secret);
    }


    static Dictionary<string, object?> HookPayload(Request request)
    {
        var payload = new Dictionary<string, object?>(request.Query);
        if (JsonPayload.IsObject(request.Body))
        {
            foreach (var field in JsonPayload.Parse(request.Body).EnumerateObject())
                payload[field.Name] = field.Value;
        }
        else if (request.Body != "")
            payload["body"] = request.Body;

        return payload;
    }


    static object PinOf(FlowPin pin) =>
        new
        {
            name = pin.Name,
            type = pin.Type.ToString().ToLowerInvariant(),
            @default = pin.Default,
            connectable = pin.Connectable,
            options = pin.Options,
            multiline = pin.Multiline,
            inline = pin.Inline,
        };


    async Task<Flow?> FindFlow(long flow) =>
        await flows.FindVisible(
            await CurrentWorkspaceId(),
            flow,
            CurrentUserId(authentication));


    static Response FlowNotFound() => Response.Json(new { error = "Flow not found" }, StatusCode.NotFound);


    static Response TooManyFlows() => Refused($"A workspace holds {FlowService.MaxFlows} flows at most");


    static Response Refused(string error) => Response.Json(new { error }, StatusCode.UnprocessableContent);
}
