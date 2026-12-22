using App.Domain.Diagrams;
using App.Infrastructure.Mcp;
using App.Middlewares;
using App.Models;
using App.Requests.Diagrams;
using App.Resources;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class DiagramController(
    Authentication authentication,
    DiagramService diagrams,
    DiagramResource resource,
    DiagramSummaryResource summaryResource,
    DiagramVersionResource versionResource,
    DiagramVersionSummaryResource versionSummaryResource) : Controller
{
    const string ContentDescription =
        "`content` is a JSON document, given as a string: `{nodes: [{id, type, label, description, ...}], edges: [{from, to, type, label, ...}], layout: {<node id>: {x, y}}}`. "
        + "Node types: `step`, `decision`, `result` (`expected`, `actual`, `challenge`) for a flowchart; `state`, `initial`, `final` for a state machine; `class` (`abstract`, `attributes`, `methods`), `interface` (`attributes`, `methods`), `enum` (`values`) for classes. "
        + "An attribute is `{name, type, visibility, static}`, a method `{name, parameters, returns, visibility, static, abstract}`, `visibility` one of public, protected, private, package. "
        + "A result shows green when `actual` is empty or matches `expected`, red when they differ, blue when `challenge` is true (no expected result is known yet, for the team to settle): leave `actual` empty when it matches. "
        + "Edge types: `arrow` (the default), `association`, `composition`, `aggregation` (these three take `from_cardinality` and `to_cardinality`, such as `1` or `0..*`), `inheritance`, `realization`, `dependency`. The `from` of a composition or an aggregation is the whole, the `from` of an inheritance or a realization is the child or the implementation, the `from` of a dependency uses its `to`. "
        + "Every kind may be mixed in one diagram. `layout` is optional: a node without a position is placed automatically by the editor, so leave it out when drawing a new diagram. getDiagramFormat gives every field and its limits";


    public override void Routes(Router router) =>
        router.Group(
            "/api/diagrams",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Get("/", List),
                Route.Post("/", Create),
                Route.Get("/format", Format),
                Route.Get("/{int:diagram}", Read),
                Route.Put("/{int:diagram}", Update),
                Route.Delete("/{int:diagram}", Delete),
                Route.Get("/{int:diagram}/versions", Versions),
                Route.Get("/versions/{int:version}", ReadVersion),
            ]);


    [Endpoint(
        "List diagrams",
        Description = "The diagrams of the current workspace, sorted by title, without their content : read one with getDiagram. Narrow the list with search, in the title",
        OperationId = "listDiagrams")]
    [ResourceResponse(
        typeof(DiagramSummaryResource),
        With = ["_updated_by"],
        IsArray = true,
        Description = "The diagrams")]
    [McpTool("list_diagrams")]
    public async Task<object> List(ListDiagramsRequest request) =>
        summaryResource.Of(await diagrams.List(await CurrentWorkspaceId(), request.Validated<string>("search")));


    [Endpoint(
        "Diagram format",
        Description = "Every field a diagram document may hold: the fields of every node and edge, then those of each node type (with its `section` in the editor palette) and of each edge type. A field that is not listed is refused",
        OperationId = "getDiagramFormat")]
    [RawResponse(
        Json = """{"node": [{"name": "id", "kind": "text", "required": true, "max_length": 100}], "node_types": [{"type": "class", "section": "classes", "label_required": true, "fields": [{"name": "abstract", "kind": "boolean", "required": false}]}], "edge": [{"name": "from", "kind": "text", "required": true, "max_length": 100}], "edge_types": [{"type": "association", "fields": [{"name": "from_cardinality", "kind": "text", "required": false, "max_length": 20}]}]}""",
        Description = "The format")]
    [McpTool("get_diagram_format")]
    public object Format(Request request) => DiagramFormat.Describe();


    [Endpoint(
        "Create diagram",
        Description = "Adds a diagram to the current workspace, empty without `content`. " + ContentDescription,
        OperationId = "createDiagram")]
    [ResourceResponse(
        typeof(DiagramResource),
        With = ["_updated_by"],
        Status = StatusCode.Created,
        Description = "The diagram, at version 1")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "nodes.2 (class invoice): attributes.0.visibility must be one of public, protected, private, package, got publik"}""",
        Description = "An invalid field or content")]
    [McpTool("create_diagram", write: true)]
    public async Task<Response> Create(CreateDiagramRequest request)
    {
        var created = await diagrams.Create(
            await CurrentWorkspaceId(),
            CurrentUserId(authentication),
            request.Validated<string>("title")!,
            request.Validated<string>("content"));

        return created.Refusal is { } refusal
            ? Refused(refusal)
            : Response.Json(resource.Of(created.Value!), StatusCode.Created);
    }


    [Endpoint(
        "Get diagram",
        Description = "A diagram with its `content` and its version : give that version back when changing the diagram, so that a change made in the meantime is not overwritten. "
            + ContentDescription,
        OperationId = "getDiagram")]
    [ResourceResponse(
        typeof(DiagramResource),
        With = ["_updated_by"],
        Description = "The diagram")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Diagram not found"}""",
        Description = "No such diagram in the current workspace")]
    [McpTool("get_diagram")]
    public async Task<object> Read(Request request, long diagram) =>
        await diagrams.Find(await CurrentWorkspaceId(), diagram) is { } found ? resource.Of(found) : DiagramNotFound();


    [Endpoint(
        "Update diagram",
        Description = "Changes the title or replaces the whole content of a diagram ; a left out field is kept. Give the version read with getDiagram : the change is refused with a 409 if the diagram changed since. Keep the `layout` read, so that the nodes the user placed stay where they are. "
            + ContentDescription,
        OperationId = "updateDiagram")]
    [ResourceResponse(
        typeof(DiagramResource),
        With = ["_updated_by"],
        Description = "The diagram")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Diagram not found"}""",
        Description = "No such diagram in the current workspace")]
    [RawResponse(
        Status = StatusCode.Conflict,
        Json = """{"error": "The diagram changed since version 3"}""",
        Description = "The diagram is no longer at the given version")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "edges.0 (a → b) joins b, a node the diagram does not hold"}""",
        Description = "An invalid field or content")]
    [McpTool("update_diagram", write: true)]
    public async Task<object> Update(UpdateDiagramRequest request, long diagram)
    {
        if (await diagrams.Find(await CurrentWorkspaceId(), diagram) is not { } found)
            return DiagramNotFound();

        return Answer(
            await diagrams.Update(
                found,
                CurrentUserId(authentication),
                request.Validated<long?>("version"),
                request.Validated<string>("title") ?? found.Title,
                request.Validated<string>("content") ?? found.Content));
    }


    [Endpoint(
        "Delete diagram",
        Description = "Deletes a diagram with its versions. Only the member who created it, or the author of the workspace, can delete it",
        OperationId = "deleteDiagram")]
    [NoContentResponse("The diagram is deleted")]
    [RawResponse(
        Status = StatusCode.Forbidden,
        Json = """{"error": "Only the member who created diagram 12, or the author of the workspace, can delete it"}""",
        Description = "The current user neither created the diagram nor the workspace")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Diagram not found"}""",
        Description = "No such diagram in the current workspace")]
    public async Task<Response> Delete(Request request, long diagram)
    {
        if (await diagrams.Find(await CurrentWorkspaceId(), diagram) is not { } found)
            return DiagramNotFound();

        return await diagrams.Delete(found, CurrentUserId(authentication)) is { } refusal
            ? Refused(refusal)
            : Response.NoContent();
    }


    [Endpoint(
        "List diagram versions",
        Description = "The versions of a diagram kept for 31 days, newest first, without their content : who drew each one, and through which agent token. Read one with getDiagramVersion",
        OperationId = "listDiagramVersions")]
    [ResourceResponse(
        typeof(DiagramVersionSummaryResource),
        With = ["_user"],
        IsArray = true,
        Description = "The versions")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Diagram not found"}""",
        Description = "No such diagram in the current workspace")]
    [McpTool("list_diagram_versions")]
    public async Task<object> Versions(Request request, long diagram) =>
        await diagrams.Find(await CurrentWorkspaceId(), diagram) is { } found
            ? versionSummaryResource.Of(await diagrams.VersionsOf(found))
            : DiagramNotFound();


    [Endpoint(
        "Get diagram version",
        Description = "A past version of a diagram, with its whole content",
        OperationId = "getDiagramVersion")]
    [ResourceResponse(
        typeof(DiagramVersionResource),
        With = ["_user"],
        Description = "The version")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Version not found"}""",
        Description = "No such version in the current workspace")]
    [McpTool("get_diagram_version")]
    public async Task<object> ReadVersion(Request request, long version) =>
        await diagrams.FindVersion(await CurrentWorkspaceId(), version) is { } found
            ? versionResource.Of(found)
            : Response.Json(new { error = "Version not found" }, StatusCode.NotFound);


    object Answer(DiagramOutcome<Diagram> outcome) =>
        outcome.Refusal is { } refusal ? Refused(refusal) : resource.Of(outcome.Value!);


    static Response Refused(DiagramRefusal refusal) => Response.Json(new { error = refusal.Message }, refusal.Status);


    static Response DiagramNotFound() => Response.Json(new { error = "Diagram not found" }, StatusCode.NotFound);
}
