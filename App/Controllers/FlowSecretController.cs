using App.Domain.Flows;
using App.Domain.Workspaces;
using App.Infrastructure.Mcp;
using App.Middlewares;
using App.Models;
using App.Requests.Flows;
using App.Resources;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class FlowSecretController(
    Authentication authentication,
    FlowService flows,
    FlowSecretService secrets,
    WorkspaceService workspaces,
    FlowSecretResource resource) : Controller
{
    public override void Routes(Router router)
    {
        router.Group(
            "/api",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Get("/workspaces/{int:workspace}/secrets", ListOfWorkspace),
                Route.Post("/workspaces/{int:workspace}/secrets", CreateForWorkspace),
                Route.Get("/flows/{int:flow}/secrets", ListOfFlow),
                Route.Post("/flows/{int:flow}/secrets", CreateForFlow),
                Route.Put("/flow-secrets/{int:secret}", Update),
                Route.Delete("/flow-secrets/{int:secret}", Delete),
            ]);
    }


    [Endpoint(
        "List workspace flow secrets",
        Description = "The secrets every flow of a workspace of the current user may use, by name, without their value",
        OperationId = "listWorkspaceFlowSecrets")]
    [ResourceResponse(
        typeof(FlowSecretResource),
        IsArray = true,
        Description = "The secrets")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Workspace not found"}""",
        Description = "A workspace the user is not a member of")]
    [McpTool("list_workspace_flow_secrets")]
    public async Task<object> ListOfWorkspace(Request request, long workspace) =>
        await IsMember(workspace) ? resource.Of(await secrets.SecretsOfWorkspace(workspace)) : WorkspaceNotFound();


    [Endpoint(
        "Create workspace flow secret",
        Description = "Adds a secret every flow of a workspace of the current user may use by its name. Its value is never given back",
        OperationId = "createWorkspaceFlowSecret")]
    [ResourceResponse(
        typeof(FlowSecretResource),
        Status = StatusCode.Created,
        Description = "The secret")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Workspace not found"}""",
        Description = "A workspace the user is not a member of")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "A secret of the workspace is already named api_token"}""",
        Description = "An invalid field, a name already taken, or too many secrets")]
    public async Task<Response> CreateForWorkspace(FlowSecretRequest request, long workspace) =>
        await IsMember(workspace) ? await Create(request, workspace, null) : WorkspaceNotFound();


    [Endpoint(
        "List flow secrets",
        Description = "The secrets of one flow, by name, without their value: they win over the secrets of the workspace of the same name",
        OperationId = "listFlowSecrets")]
    [ResourceResponse(
        typeof(FlowSecretResource),
        IsArray = true,
        Description = "The secrets")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Flow not found"}""",
        Description = "No such flow in the current workspace")]
    [McpTool("list_flow_secrets")]
    public async Task<object> ListOfFlow(Request request, long flow) =>
        await FindFlow(flow) is { } found ? resource.Of(await secrets.SecretsOf(found)) : FlowNotFound();


    [Endpoint(
        "Create flow secret",
        Description = "Adds a secret to one flow. Its value is never given back",
        OperationId = "createFlowSecret")]
    [ResourceResponse(
        typeof(FlowSecretResource),
        Status = StatusCode.Created,
        Description = "The secret")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Flow not found"}""",
        Description = "No such flow in the current workspace")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "A secret of this flow is already named api_token"}""",
        Description = "An invalid field, a name already taken, or too many secrets")]
    public async Task<Response> CreateForFlow(FlowSecretRequest request, long flow) =>
        await FindFlow(flow) is { } found ? await Create(request, found.Workspace, found) : FlowNotFound();


    [Endpoint(
        "Update flow secret",
        Description = "Renames a secret, and replaces its value when `value` is given. Only its author changes it",
        OperationId = "updateFlowSecret")]
    [ResourceResponse(
        typeof(FlowSecretResource),
        Description = "The secret")]
    [RawResponse(
        Status = StatusCode.Forbidden,
        Json = """{"error": "Only the author of a secret changes it"}""",
        Description = "A secret of another member")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Secret not found"}""",
        Description = "No such secret in a workspace of the user")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "A secret of the workspace is already named api_token"}""",
        Description = "An invalid field or a name already taken")]
    public async Task<Response> Update(UpdateFlowSecretRequest request, long secret)
    {
        if (await FindSecret(secret) is not ({ } found, var flow))
            return SecretNotFound();
        if (found.User != CurrentUserId(authentication))
            return NotTheAuthor();

        var name = request.Validated<string>("name")!;
        if (await secrets.IsNameTaken(found.Workspace, found.Flow, name, except: found.Id))
            return NameTaken(flow, name);

        return Response.Json(
            resource.Of(
                await secrets.Update(
                    found,
                    flow,
                    CurrentUserId(authentication),
                    name,
                    request.Validated<string?>("value"))));
    }


    [Endpoint(
        "Delete flow secret",
        Description = "Deletes a secret: the blocks naming it fail until another secret takes its name. Only its author deletes it",
        OperationId = "deleteFlowSecret")]
    [NoContentResponse("The secret is deleted")]
    [RawResponse(
        Status = StatusCode.Forbidden,
        Json = """{"error": "Only the author of a secret changes it"}""",
        Description = "A secret of another member")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Secret not found"}""",
        Description = "No such secret in a workspace of the user")]
    public async Task<Response> Delete(Request request, long secret)
    {
        if (await FindSecret(secret) is not ({ } found, var flow))
            return SecretNotFound();
        if (found.User != CurrentUserId(authentication))
            return NotTheAuthor();

        await secrets.Delete(found, flow, CurrentUserId(authentication));
        return Response.NoContent();
    }


    async Task<Response> Create(FlowSecretRequest request, long workspace, Flow? flow)
    {
        if (await secrets.CountOf(workspace) >= FlowSecretService.MaxSecrets)
            return Refused($"A workspace holds {FlowSecretService.MaxSecrets} secrets at most");

        var name = request.Validated<string>("name")!;
        if (await secrets.IsNameTaken(workspace, flow?.Id, name))
            return NameTaken(flow, name);

        var secret = await secrets.Create(
            workspace,
            flow,
            CurrentUserId(authentication),
            name,
            request.Validated<string>("value")!);
        return Response.Json(resource.Of(secret), StatusCode.Created);
    }


    // A secret of a workspace the user left, or of a flow they do not see, does not exist for them
    async Task<(FlowSecret Secret, Flow? Flow)?> FindSecret(long id)
    {
        if (await FlowSecret.FindAsync(id) is not { } secret || !await IsMember(secret.Workspace))
            return null;
        if (secret.Flow is not { } flowId)
            return (secret, null);

        return await flows.FindVisible(secret.Workspace, flowId, CurrentUserId(authentication)) is { } flow
            ? (secret, flow)
            : null;
    }


    async Task<Flow?> FindFlow(long flow) =>
        await flows.FindVisible(
            await CurrentWorkspaceId(),
            flow,
            CurrentUserId(authentication));


    async Task<bool> IsMember(long workspace) =>
        (await workspaces.ReachableIds(CurrentUserId(authentication))).Contains(workspace);


    static Response NameTaken(Flow? flow, string name) =>
        Refused(
            flow is null
                ? $"A secret of the workspace is already named {name}"
                : $"A secret of this flow is already named {name}");


    static Response NotTheAuthor() =>
        Response.Json(
            new { error = "Only the author of a secret changes it" },
            StatusCode.Forbidden);


    static Response SecretNotFound() => Response.Json(new { error = "Secret not found" }, StatusCode.NotFound);


    static Response WorkspaceNotFound() => Response.Json(new { error = "Workspace not found" }, StatusCode.NotFound);


    static Response FlowNotFound() => Response.Json(new { error = "Flow not found" }, StatusCode.NotFound);


    static Response Refused(string error) => Response.Json(new { error }, StatusCode.UnprocessableContent);
}
