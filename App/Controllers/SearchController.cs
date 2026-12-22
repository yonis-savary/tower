using App.Domain.Search;
using App.Infrastructure.Mcp;
using App.Middlewares;
using App.Models;
using App.Requests.Search;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class SearchController(WorkspaceSearch search) : Controller
{
    public override void Routes(Router router) =>
        router.Group(
            "/api",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Get("/search", Search),
            ]);


    [Endpoint(
        "Search workspace",
        Description = "Finds `q` (2 to 100 characters) in the current workspace, by type and in this order : merge requests (title, repository, branch), Jira issues (key, summary), tasks (title, description), quick actions (name, event type, description), documentation pages (title, content). At most 5 results a type, the unfinished ones first ; `done` marks a closed merge request, a finished issue or task, an archived page. A section the workspace does not show is not searched. `url` is the external link of a merge request or an issue",
        OperationId = "searchWorkspace")]
    [RawResponse(
        Json = """[{"type": "jira_issue", "id": 12, "title": "Fix the login form", "detail": "APP-42 · In progress", "url": "https://example.atlassian.net/browse/APP-42", "done": false}]""",
        Description = "The results")]
    [McpTool("search_workspace")]
    public async Task<object> Search(SearchRequest request)
    {
        var workspace = (await Workspace.FindAsync(await CurrentWorkspaceId()))!;
        var results = await search.Search(workspace, request.Validated<string>("q")!.Trim());

        return results.Select(result => result.ToOutput()).ToList();
    }
}
