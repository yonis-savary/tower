using App.Domain.Integrations;
using App.Domain.Integrations.Jira;
using App.Middlewares;
using App.Requests.Integrations;
using App.Resources;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class IntegrationController(
    IntegrationService integrations,
    PullRequestSync sync,
    JiraIssueSync jiraSync,
    JiraProfileService jiraProfiles,
    IntegrationResource resource,
    GitHubIntegrationResource gitHubResource,
    JiraIntegrationResource jiraResource,
    JiraProfileResource profileResource) : Controller
{
    public override void Routes(Router router) =>
        router.Group(
            "/api",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Get("/integrations/bitbucket", Show),
                Route.Put("/integrations/bitbucket", Save),
                Route.Delete("/integrations/bitbucket", Delete),
                Route.Post("/integrations/bitbucket/sync", Synchronize),
                Route.Get("/integrations/github", ShowGitHub),
                Route.Put("/integrations/github", SaveGitHub),
                Route.Delete("/integrations/github", DeleteGitHub),
                Route.Post("/integrations/github/sync", SynchronizeGitHub),
                Route.Get("/integrations/jira", ShowJira),
                Route.Put("/integrations/jira", SaveJira),
                Route.Delete("/integrations/jira", DeleteJira),
                Route.Post("/integrations/jira/sync", SynchronizeJira),
                Route.Post("/integrations/jira/profiles", CreateJiraProfile),
                Route.Put("/integrations/jira/profiles/{int:profile}", UpdateJiraProfile),
                Route.Delete("/integrations/jira/profiles/{int:profile}", DeleteJiraProfile),
            ]);


    [Endpoint(
        "Get Bitbucket integration",
        Description = "The Bitbucket integration of the current workspace, without its token",
        OperationId = "getBitbucketIntegration")]
    [ResourceResponse(
        typeof(IntegrationResource),
        Description = "The integration")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Integration not found"}""",
        Description = "The current workspace has no Bitbucket integration")]
    public async Task<object> Show(Request request) =>
        await integrations.FindBitbucket(await CurrentWorkspaceId()) is { } integration
            ? resource.Of(integration)
            : NotFound();


    [Endpoint(
        "Save Bitbucket integration",
        Description = "Creates or updates the Bitbucket integration of the current workspace. Without token, the current one is kept",
        OperationId = "saveBitbucketIntegration")]
    [ResourceResponse(
        typeof(IntegrationResource),
        Description = "The integration")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "A token is required"}""",
        Description = "No token was given for a new integration, or an invalid field")]
    public async Task<object> Save(SaveBitbucketRequest request)
    {
        var workspace = await CurrentWorkspaceId();
        var token = request.Token();
        if (token is null && await integrations.FindBitbucket(workspace) is null)
            return Response.Json(new { error = "A token is required" }, StatusCode.UnprocessableContent);

        return resource.Of(
            await integrations.SaveBitbucket(
                workspace,
                request.Validated<string>("workspace")!,
                request.Validated<string>("email")!,
                token));
    }


    [Endpoint(
        "Delete Bitbucket integration",
        Description = "Deletes the Bitbucket integration of the current workspace, its token and its pull requests",
        OperationId = "deleteBitbucketIntegration")]
    [NoContentResponse("The integration is deleted")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Integration not found"}""",
        Description = "The current workspace has no Bitbucket integration")]
    public async Task<Response> Delete(Request request)
    {
        if (await integrations.FindBitbucket(await CurrentWorkspaceId()) is not { } integration)
            return NotFound();

        await integrations.Delete(integration);
        return Response.NoContent();
    }


    [Endpoint(
        "Synchronize Bitbucket integration",
        Description = "Reads Bitbucket now instead of waiting for the next scheduled run. A failure is reported in `last_error`",
        OperationId = "syncBitbucketIntegration")]
    [ResourceResponse(
        typeof(IntegrationResource),
        Description = "The integration after the run")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Integration not found"}""",
        Description = "The current workspace has no Bitbucket integration")]
    public async Task<object> Synchronize(Request request)
    {
        if (await integrations.FindBitbucket(await CurrentWorkspaceId()) is not { } integration)
            return NotFound();

        await sync.Sync(integration);
        return resource.Of(integration);
    }


    [Endpoint(
        "Get GitHub integration",
        Description = "The GitHub integration of the current workspace, without its token",
        OperationId = "getGitHubIntegration")]
    [ResourceResponse(
        typeof(GitHubIntegrationResource),
        Description = "The integration")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Integration not found"}""",
        Description = "The current workspace has no GitHub integration")]
    public async Task<object> ShowGitHub(Request request) =>
        await integrations.FindGitHub(await CurrentWorkspaceId()) is { } integration
            ? gitHubResource.Of(integration)
            : NotFound();


    [Endpoint(
        "Save GitHub integration",
        Description = "Creates or updates the GitHub integration of the current workspace. `owner` is the user or organization whose repositories are read by their name alone. A token is checked against GitHub, which gives its account; without token, the current one is kept",
        OperationId = "saveGitHubIntegration")]
    [ResourceResponse(
        typeof(GitHubIntegrationResource),
        Description = "The integration")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "GitHub refused the token"}""",
        Description = "No token was given for a new integration, GitHub refused it, or an invalid field")]
    public async Task<object> SaveGitHub(SaveGitHubRequest request)
    {
        var workspace = await CurrentWorkspaceId();
        var token = request.Token();
        if (token is null && await integrations.FindGitHub(workspace) is null)
            return Response.Json(new { error = "A token is required" }, StatusCode.UnprocessableContent);

        var account = token is null ? null : await integrations.GitHubAccountOf(token);
        if (token is not null && account is null)
            return Response.Json(new { error = "GitHub refused the token" }, StatusCode.UnprocessableContent);

        return gitHubResource.Of(
            await integrations.SaveGitHub(workspace, request.Validated<string>("owner")!, token, account));
    }


    [Endpoint(
        "Delete GitHub integration",
        Description = "Deletes the GitHub integration of the current workspace, its token and its pull requests",
        OperationId = "deleteGitHubIntegration")]
    [NoContentResponse("The integration is deleted")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Integration not found"}""",
        Description = "The current workspace has no GitHub integration")]
    public async Task<Response> DeleteGitHub(Request request)
    {
        if (await integrations.FindGitHub(await CurrentWorkspaceId()) is not { } integration)
            return NotFound();

        await integrations.Delete(integration);
        return Response.NoContent();
    }


    [Endpoint(
        "Synchronize GitHub integration",
        Description = "Reads GitHub now instead of waiting for the next scheduled run. A failure is reported in `last_error`",
        OperationId = "syncGitHubIntegration")]
    [ResourceResponse(
        typeof(GitHubIntegrationResource),
        Description = "The integration after the run")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Integration not found"}""",
        Description = "The current workspace has no GitHub integration")]
    public async Task<object> SynchronizeGitHub(Request request)
    {
        if (await integrations.FindGitHub(await CurrentWorkspaceId()) is not { } integration)
            return NotFound();

        await sync.Sync(integration);
        return gitHubResource.Of(integration);
    }


    [Endpoint(
        "Get Jira integration",
        Description = "The Jira integration of the current workspace, without its token",
        OperationId = "getJiraIntegration")]
    [ResourceResponse(
        typeof(JiraIntegrationResource),
        Description = "The integration")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Integration not found"}""",
        Description = "The current workspace has no Jira integration")]
    public async Task<object> ShowJira(Request request) =>
        await integrations.FindJira(await CurrentWorkspaceId()) is { } integration
            ? jiraResource.Of(integration)
            : NotFound();


    [Endpoint(
        "Save Jira integration",
        Description = "Creates or updates the Jira integration of the current workspace. Without token, the current one is kept",
        OperationId = "saveJiraIntegration")]
    [ResourceResponse(
        typeof(JiraIntegrationResource),
        Description = "The integration")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "A token is required"}""",
        Description = "No token was given for a new integration, or an invalid field")]
    public async Task<object> SaveJira(SaveJiraRequest request)
    {
        var workspace = await CurrentWorkspaceId();
        var token = request.Token();
        if (token is null && await integrations.FindJira(workspace) is null)
            return Response.Json(new { error = "A token is required" }, StatusCode.UnprocessableContent);

        return jiraResource.Of(
            await integrations.SaveJira(
                workspace,
                request.Validated<string>("site")!,
                request.Validated<string>("email")!,
                token));
    }


    [Endpoint(
        "Delete Jira integration",
        Description = "Deletes the Jira integration of the current workspace, its token, its profiles and its issues. Their tasks stay, unlinked",
        OperationId = "deleteJiraIntegration")]
    [NoContentResponse("The integration is deleted")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Integration not found"}""",
        Description = "The current workspace has no Jira integration")]
    public async Task<Response> DeleteJira(Request request)
    {
        if (await integrations.FindJira(await CurrentWorkspaceId()) is not { } integration)
            return NotFound();

        await integrations.Delete(integration);
        return Response.NoContent();
    }


    [Endpoint(
        "Synchronize Jira integration",
        Description = "Reads Jira now instead of waiting for the next scheduled run. A failure is reported in `last_error`",
        OperationId = "syncJiraIntegration")]
    [ResourceResponse(
        typeof(JiraIntegrationResource),
        Description = "The integration after the run")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Integration not found"}""",
        Description = "The current workspace has no Jira integration")]
    public async Task<object> SynchronizeJira(Request request)
    {
        if (await integrations.FindJira(await CurrentWorkspaceId()) is not { } integration)
            return NotFound();

        await jiraSync.Sync(integration);
        return jiraResource.Of(integration);
    }


    [Endpoint(
        "Create Jira profile",
        Description = "Adds a profile to the Jira integration of the current workspace: a board to follow, narrowed by an optional JQL condition. Without name, the profile shows the name of its board. Its issues are read on the next sync, without being announced",
        OperationId = "createJiraProfile")]
    [ResourceResponse(
        typeof(JiraProfileResource),
        Status = StatusCode.Created,
        Description = "The profile")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Integration not found"}""",
        Description = "The current workspace has no Jira integration")]
    public async Task<object> CreateJiraProfile(SaveJiraProfileRequest request)
    {
        if (await integrations.FindJira(await CurrentWorkspaceId()) is not { } integration)
            return NotFound();

        var profile = await jiraProfiles.Create(integration, request.Name(), request.Board(), request.Jql());
        return Response.Json(profileResource.Of(profile), StatusCode.Created);
    }


    [Endpoint(
        "Update Jira profile",
        Description = "Changes the name, the board and the JQL condition of a Jira profile. Another board or condition is read again from a new reference: the issues no other profile shows leave without being announced",
        OperationId = "updateJiraProfile")]
    [ResourceResponse(
        typeof(JiraProfileResource),
        Description = "The profile")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Profile not found"}""",
        Description = "No such profile in the current workspace")]
    public async Task<object> UpdateJiraProfile(SaveJiraProfileRequest request, long profile)
    {
        if (await jiraProfiles.Find(await CurrentWorkspaceId(), profile) is not { } found)
            return ProfileNotFound();

        return profileResource.Of(await jiraProfiles.Update(found, request.Name(), request.Board(), request.Jql()));
    }


    [Endpoint(
        "Delete Jira profile",
        Description = "Deletes a Jira profile. The issues no other profile shows leave without being announced, those linked to a task stay",
        OperationId = "deleteJiraProfile")]
    [NoContentResponse("The profile is deleted")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Profile not found"}""",
        Description = "No such profile in the current workspace")]
    public async Task<Response> DeleteJiraProfile(Request request, long profile)
    {
        if (await jiraProfiles.Find(await CurrentWorkspaceId(), profile) is not { } found)
            return ProfileNotFound();

        await jiraProfiles.Delete(found);
        return Response.NoContent();
    }


    static Response ProfileNotFound() => Response.Json(new { error = "Profile not found" }, StatusCode.NotFound);


    static Response NotFound() => Response.Json(new { error = "Integration not found" }, StatusCode.NotFound);
}
