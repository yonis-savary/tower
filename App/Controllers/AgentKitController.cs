using App.Domain.AgentKit;
using App.Mcp;
using App.Middlewares;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class AgentKitController(AgentKitService kit) : Controller
{
    public override void Routes(Router router)
    {
        router.Group(
            "/api/agent-kit",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Get("/", List),
                Route.Get("/files/{name}", File),
            ]);

        // Fetched from a terminal to install or update the kit: it holds no secret
        router.AddRoutes(Route.Get("/api/agent-kit/archive", Archive));
    }


    [Endpoint(
        "List agent kit",
        Description = "The guidelines and skills that prepare an agent to work with Tower: how Tower, its events and its connectors work. Read one with getAgentKitFile",
        OperationId = "listAgentKit")]
    [RawResponse(
        Json = """[{"name": "tower_guidelines", "kind": "guidelines", "path": "tower_guidelines.md", "description": "Tower — guidelines for agents"}]""",
        Description = "The files of the kit, guidelines first")]
    [McpTool("list_agent_kit")]
    public object List(Request request) =>
        kit.Files()
            .Select(file => new
            {
                name = file.Name,
                kind = file.Kind,
                path = file.Path,
                description = file.Description,
            })
            .ToList();


    [Endpoint(
        "Get agent kit file",
        Description = "One guideline or skill of the agent kit, in Markdown, by its name (tower_guidelines…)",
        OperationId = "getAgentKitFile")]
    [RawResponse(
        MimeType = "text/markdown",
        Description = "The file")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "File not found"}""",
        Description = "No such file in the kit")]
    [McpTool("get_agent_kit_file")]
    public Response File(Request request, string name) =>
        kit.Find(name) is { } file
            ? new Response(
                StatusCode.Ok,
                file.Content,
                new Dictionary<string, string>
                {
                    ["Content-Type"] = "text/markdown; charset=utf-8",
                    ["Content-Disposition"] = $"attachment; filename=\"{Path.GetFileName(file.Path)}\"",
                })
            : Response.Json(new { error = "File not found" }, StatusCode.NotFound);


    [Endpoint(
        "Download agent kit",
        Description = "Every guideline and skill of the agent kit in a zip, laid out as an agent reads them, with the connector when it is built into this image. Needs no session, so that a terminal command installs or updates the kit",
        OperationId = "downloadAgentKit")]
    [RawResponse(
        MimeType = "application/zip",
        Description = AgentKitService.ArchiveName)]
    public Response Archive(Request request) =>
        Response.Bytes(kit.Archive(), "application/zip", AgentKitService.ArchiveName);
}
