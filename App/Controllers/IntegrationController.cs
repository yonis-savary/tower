using App.Domain.Integrations;
using App.Middlewares;
using App.Requests;
using App.Resources;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class IntegrationController(
    IntegrationService integrations,
    PullRequestSync sync,
    IntegrationResource resource) : Controller
{
    public override void Routes(Router router) =>
        router.Group("/api", [typeof(IsAuthenticated)], routes: [
            Route.Get("/integrations/bitbucket", Show),
            Route.Put("/integrations/bitbucket", Save),
            Route.Delete("/integrations/bitbucket", Delete),
            Route.Post("/integrations/bitbucket/sync", Synchronize),
        ]);

    [Endpoint("Get Bitbucket integration", Description = "The Bitbucket integration of the current workspace, without its token", OperationId = "getBitbucketIntegration")]
    [ResourceResponse(typeof(IntegrationResource), Description = "The integration")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Integration not found"}""", Description = "The current workspace has no Bitbucket integration")]
    public async Task<object> Show(Request request) =>
        await integrations.FindBitbucket(await CurrentWorkspaceId()) is { } integration ? resource.Of(integration) : NotFound();

    [Endpoint("Save Bitbucket integration", Description = "Creates or updates the Bitbucket integration of the current workspace. Without token, the current one is kept", OperationId = "saveBitbucketIntegration")]
    [ResourceResponse(typeof(IntegrationResource), Description = "The integration")]
    [RawResponse(Status = StatusCode.UnprocessableContent, Json = """{"error": "A token is required"}""", Description = "No token was given for a new integration, or an invalid field")]
    public async Task<object> Save(SaveBitbucketRequest request)
    {
        var workspace = await CurrentWorkspaceId();
        var token = request.Token();
        if (token is null && await integrations.FindBitbucket(workspace) is null)
            return Response.Json(new { error = "A token is required" }, StatusCode.UnprocessableContent);

        return resource.Of(await integrations.SaveBitbucket(workspace, request.Validated<string>("workspace")!, request.Validated<string>("email")!, token));
    }

    [Endpoint("Delete Bitbucket integration", Description = "Deletes the Bitbucket integration of the current workspace, its token and its pull requests", OperationId = "deleteBitbucketIntegration")]
    [NoContentResponse("The integration is deleted")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Integration not found"}""", Description = "The current workspace has no Bitbucket integration")]
    public async Task<Response> Delete(Request request)
    {
        if (await integrations.FindBitbucket(await CurrentWorkspaceId()) is not { } integration)
            return NotFound();

        await integrations.Delete(integration);
        return Response.NoContent();
    }

    [Endpoint("Synchronize Bitbucket integration", Description = "Reads Bitbucket now instead of waiting for the next scheduled run. A failure is reported in `last_error`", OperationId = "syncBitbucketIntegration")]
    [ResourceResponse(typeof(IntegrationResource), Description = "The integration after the run")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Integration not found"}""", Description = "The current workspace has no Bitbucket integration")]
    public async Task<object> Synchronize(Request request)
    {
        if (await integrations.FindBitbucket(await CurrentWorkspaceId()) is not { } integration)
            return NotFound();

        await sync.Sync(integration);
        return resource.Of(integration);
    }

    static Response NotFound() => Response.Json(new { error = "Integration not found" }, StatusCode.NotFound);
}
