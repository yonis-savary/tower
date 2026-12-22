using App.Domain.Histories;
using App.Domain.Workspaces;
using App.Infrastructure.Security;
using App.Middlewares;
using App.Requests.Accounts;
using App.Resources;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class ApiTokenController(
    Authentication authentication,
    ApiTokenService tokens,
    HistoryService history,
    ApiTokenResource resource) : Controller
{
    public override void Routes(Router router) =>
        router.Group(
            "/api/tokens",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Get("/", List),
                Route.Get("/workspace", ListWorkspace),
                Route.Post("/", Create),
                Route.Delete("/{int:token}", Revoke),
            ]);


    [Endpoint(
        "List API tokens",
        Description = "The API tokens of the user for the current workspace, newest first",
        OperationId = "listApiTokens")]
    [ResourceResponse(
        typeof(ApiTokenResource),
        IsArray = true,
        Description = "The tokens")]
    public async Task<object> List(Request request) =>
        resource.Of(await tokens.ListFor(CurrentUserId(authentication), await CurrentWorkspaceId(authentication)));


    [Endpoint(
        "List workspace API tokens",
        Description = "The API tokens of every member for the current workspace, oldest first: the agents drawn on the home circuit",
        OperationId = "listWorkspaceApiTokens")]
    [ResourceResponse(
        typeof(ApiTokenResource),
        IsArray = true,
        Description = "The tokens")]
    public async Task<object> ListWorkspace(Request request) =>
        resource.Of(await tokens.ListForWorkspace(await CurrentWorkspaceId(authentication)));


    [Endpoint(
        "Create API token",
        Description = "Creates an API token of the user for the current workspace. Its value is only given by this answer",
        OperationId = "createApiToken")]
    [ResourceResponse(
        typeof(ApiTokenResource),
        Key = "token",
        Json = """{"value": "tower_abcdef"}""",
        Status = StatusCode.Created,
        Description = "The token and its value")]
    [RawResponse(
        Status = StatusCode.Conflict,
        Json = """{"error": "MCP access is blocked for this workspace"}""",
        Description = "The workspace refuses MCP connections")]
    public async Task<Response> Create(CreateApiTokenRequest request)
    {
        var workspace = await CurrentWorkspace(authentication);
        if (workspace.McpAccess == WorkspaceService.McpBlocked)
            return Response.Json(new { error = "MCP access is blocked for this workspace" }, StatusCode.Conflict);

        var (token, value) = await tokens.Create(
            CurrentUserId(authentication),
            workspace.Id,
            request.Validated<string>("name")!,
            request.Validated<string>("scope")!,
            request.Validated<long?>("expires_in_days") is { } days ? (int)days : null);
        await history.Log(
            token.Workspace,
            "token.created",
            new Dictionary<string, object?>
            {
                ["name"] = token.Name,
                ["scope"] = token.Scope,
            },
            user: token.User);

        return Response.Json(
            new
            {
                token = resource.Of(token),
                value,
            },
            StatusCode.Created);
    }


    [Endpoint(
        "Revoke API token",
        Description = "Deletes an API token of the user for the current workspace: it stops working at once",
        OperationId = "revokeApiToken")]
    [NoContentResponse("The token is revoked")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Token not found"}""",
        Description = "No such token for this user in the current workspace")]
    public async Task<Response> Revoke(Request request, long token)
    {
        if (await tokens.Find(CurrentUserId(authentication), await CurrentWorkspaceId(authentication), token) is not
            { } found)
            return Response.Json(new { error = "Token not found" }, StatusCode.NotFound);

        await tokens.Revoke(found);
        await history.Log(
            found.Workspace,
            "token.revoked",
            new Dictionary<string, object?> { ["name"] = found.Name },
            user: found.User);

        return Response.NoContent();
    }
}
