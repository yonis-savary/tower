using App.Channels;
using App.Domain.AccessKeys;
using App.Domain.Workspaces;
using App.Infrastructure.Favicons;
using App.Middlewares;
using App.Models;
using App.Requests.Workspaces;
using App.Resources;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class WorkspaceController(
    Authentication authentication,
    WorkspaceService workspaces,
    WorkspaceDevicesChannel devicesChannel,
    WorkspaceIconService icons,
    AccessKeyService keys,
    DevicesChannel devices,
    WorkspaceResource resource,
    UserResource users) : Controller
{
    public override void Routes(Router router)
    {
        router.Group(
            "/api/workspaces",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Get("/", List),
                Route.Get("/current", Current),
                Route.Put("/current", Select),
                Route.Get("/current/socket", Socket),
                Route.Post("/", Create),
                Route.Put("/{int:workspace}", Update),
                Route.Delete("/{int:workspace}", Delete),
                Route.Get("/{int:workspace}/icon", Icon),
                Route.Put("/{int:workspace}/icon", SetIcon),
                Route.Delete("/{int:workspace}/icon", RemoveIcon),
                Route.Get("/{int:workspace}/members", Members),
                Route.Post("/{int:workspace}/members", AddMember),
                Route.Delete("/{int:workspace}/members/{int:user}", RemoveMember),
            ]);

        // Fetched by the browser for a push notification, without a session: the random file name guards it
        router.AddRoutes(Route.Get("/api/workspace-icons/{file}", PublicIcon));
    }


    [Endpoint(
        "List workspaces",
        Description = "The workspaces the current user is a member of",
        OperationId = "listWorkspaces")]
    [ResourceResponse(
        typeof(WorkspaceResource),
        IsArray = true,
        Description = "The workspaces of the user")]
    public async Task<object> List(Request request) =>
        resource.Of(await workspaces.ListFor(CurrentUserId(authentication)));


    [Endpoint(
        "Current workspace",
        Description = "The workspace selected in the current session",
        OperationId = "getCurrentWorkspace")]
    [ResourceResponse(
        typeof(WorkspaceResource),
        Description = "The selected workspace")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "No workspace"}""",
        Description = "The user belongs to no workspace")]
    public async Task<object> Current(Request request) =>
        await workspaces.Current(CurrentUserId(authentication)) is { } workspace
            ? resource.Of(workspace)
            : Response.Json(new { error = "No workspace" }, StatusCode.NotFound);


    [Endpoint(
        "Workspace socket",
        Description = "The path of the websocket following the devices of the current workspace; the session opens it on the host and with the scheme of its page",
        OperationId = "getWorkspaceSocket")]
    [RawResponse(
        Json = """{"path": "/workspaces/1/devices"}""",
        Description = "The path to open")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "No workspace"}""",
        Description = "The user belongs to no workspace")]
    public async Task<object> Socket(Request request)
    {
        if (await workspaces.Current(CurrentUserId(authentication)) is not { } workspace)
            return Response.Json(new { error = "No workspace" }, StatusCode.NotFound);

        return new { path = devicesChannel.GetPath(workspace.Id) };
    }


    [Endpoint(
        "Select workspace",
        Description = "Changes the workspace of the current session",
        OperationId = "selectWorkspace")]
    [ResourceResponse(
        typeof(WorkspaceResource),
        Description = "The newly selected workspace")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Workspace not found"}""",
        Description = "The workspace does not exist or the user is not a member of it")]
    public async Task<object> Select(SelectWorkspaceRequest request) =>
        await workspaces.Select(CurrentUserId(authentication), request.Validated<long>("workspace")) is { } workspace
            ? resource.Of(workspace)
            : WorkspaceNotFound();


    [Endpoint(
        "Create workspace",
        Description = "Creates a workspace whose only member is the current user. It is not selected",
        OperationId = "createWorkspace")]
    [ResourceResponse(
        typeof(WorkspaceResource),
        Status = StatusCode.Created,
        Description = "The workspace")]
    public async Task<Response> Create(WorkspaceNameRequest request)
    {
        var workspace = await workspaces.Create(CurrentUserId(authentication), request.Validated<string>("name")!);
        return Response.Json(resource.Of(workspace), StatusCode.Created);
    }


    [Endpoint(
        "Update workspace",
        Description = "Changes the name, the accent color and, when given, the sections, the MCP access and the agenda reminder (minutes before an item starts, null for none) of a workspace the current user is a member of",
        OperationId = "updateWorkspace")]
    [ResourceResponse(
        typeof(WorkspaceResource),
        Description = "The workspace")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Workspace not found"}""",
        Description = "The workspace does not exist or the user is not a member of it")]
    public async Task<object> Update(UpdateWorkspaceRequest request, long workspace)
    {
        if (await WorkspaceOfUser(workspace) is not { } found)
            return WorkspaceNotFound();

        var validated = (IReadOnlyDictionary<string, object?>)request.Validated()!;
        var updated = await workspaces.Update(
            found,
            request.Validated<string>("name")!,
            request.Validated<string>("accent_color"),
            request.Validated<IEnumerable<object?>>("sections")?.OfType<string>(),
            request.Validated<string>("mcp_access"),
            changesAgendaReminder: validated.ContainsKey("agenda_reminder_minutes"),
            agendaReminderMinutes: request.Validated<long?>("agenda_reminder_minutes"));

        return resource.Of(updated);
    }


    [Endpoint(
        "Delete workspace",
        Description = "Deletes a workspace and everything it holds : tasks, sprints, history, integrations, flows, access keys, API tokens, members. Only its author can, and not their last workspace",
        OperationId = "deleteWorkspace")]
    [NoContentResponse("The workspace is deleted")]
    [RawResponse(
        Status = StatusCode.Forbidden,
        Json = """{"error": "Only the author deletes a workspace"}""",
        Description = "The current user is a member but not the author")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Workspace not found"}""",
        Description = "The workspace does not exist or the user is not a member of it")]
    [RawResponse(
        Status = StatusCode.Conflict,
        Json = """{"error": "Keep at least one workspace"}""",
        Description = "This is the last workspace the current user is a member of")]
    public async Task<Response> Delete(Request request, long workspace)
    {
        if (await WorkspaceOfUser(workspace) is not { } found)
            return WorkspaceNotFound();

        var userId = CurrentUserId(authentication);
        if (found.Author != userId)
            return Response.Json(new { error = "Only the author deletes a workspace" }, StatusCode.Forbidden);
        if (await workspaces.IsLastWorkspaceOf(userId))
            return Response.Json(new { error = "Keep at least one workspace" }, StatusCode.Conflict);

        await workspaces.Delete(found);
        return Response.NoContent();
    }


    [Endpoint(
        "Get workspace icon",
        Description = "The icon of a workspace : the image a member uploaded (PNG or JPEG), else the logo of Tower in the workspace color (SVG). The page uses it as its favicon",
        OperationId = "getWorkspaceIcon")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Workspace not found"}""",
        Description = "The workspace does not exist or the user is not a member of it")]
    public async Task<Response> Icon(Request request, long workspace) =>
        await WorkspaceOfUser(workspace) is { } found ? IconResponse(icons.Of(found)) : WorkspaceNotFound();


    [Endpoint(
        "Get public workspace icon",
        Description = "The uploaded image of a workspace, by the random name of its file, without a session : the browser fetches it to show a push notification, often with no Tower page open. The name changes with each upload",
        OperationId = "getPublicWorkspaceIcon")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Icon not found"}""",
        Description = "No workspace has this image, or it was replaced")]
    public async Task<Response> PublicIcon(Request request, string file) =>
        await icons.OfPublicFile(file) is { } icon
            ? IconResponse(icon)
            : Response.Json(new { error = "Icon not found" }, StatusCode.NotFound);


    [Endpoint(
        "Set workspace icon",
        Description = "Replaces the icon of a workspace the current user is a member of. The body is the image itself, PNG or JPEG, 1 MiB at most",
        OperationId = "setWorkspaceIcon")]
    [RawBody("image/png")]
    [ResourceResponse(
        typeof(WorkspaceResource),
        Description = "The workspace")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Workspace not found"}""",
        Description = "The workspace does not exist or the user is not a member of it")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "The icon must be a PNG or JPEG image"}""",
        Description = "Not a PNG or JPEG image, or larger than 1 MiB")]
    public async Task<object> SetIcon(Request request, long workspace)
    {
        if (await WorkspaceOfUser(workspace) is not { } found)
            return WorkspaceNotFound();

        var content = request.RawBody;
        if (content.Length > WorkspaceIconService.MaxSize)
            return Response.Json(new { error = "The icon must not exceed 1 MiB" }, StatusCode.UnprocessableContent);
        if (icons.TypeOf(content) is not { } type)
            return Response.Json(
                new { error = "The icon must be a PNG or JPEG image" },
                StatusCode.UnprocessableContent);

        return resource.Of(await icons.Set(found, content, type));
    }


    [Endpoint(
        "Remove workspace icon",
        Description = "Removes the uploaded icon of a workspace : it gets the logo of Tower in its color back",
        OperationId = "removeWorkspaceIcon")]
    [ResourceResponse(
        typeof(WorkspaceResource),
        Description = "The workspace")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Workspace not found"}""",
        Description = "The workspace does not exist or the user is not a member of it")]
    public async Task<object> RemoveIcon(Request request, long workspace) =>
        await WorkspaceOfUser(workspace) is { } found ? resource.Of(await icons.Remove(found)) : WorkspaceNotFound();


    [Endpoint(
        "List workspace members",
        Description = "The members of a workspace the current user is a member of, oldest first",
        OperationId = "listWorkspaceMembers")]
    [ResourceResponse(
        typeof(UserResource),
        IsArray = true,
        Description = "The members")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Workspace not found"}""",
        Description = "The workspace does not exist or the user is not a member of it")]
    public async Task<object> Members(Request request, long workspace) =>
        await WorkspaceOfUser(workspace) is { } found ? users.Of(await workspaces.Members(found)) : WorkspaceNotFound();


    [Endpoint(
        "Add workspace member",
        Description = "Adds the user with this e-mail to the workspace. Adding a member again changes nothing",
        OperationId = "addWorkspaceMember")]
    [ResourceResponse(
        typeof(UserResource),
        Description = "The member")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Workspace not found"}""",
        Description = "The workspace does not exist or the user is not a member of it")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "No account with this e-mail"}""",
        Description = "No active account has this e-mail, or an invalid field")]
    public async Task<object> AddMember(AddWorkspaceMemberRequest request, long workspace)
    {
        if (await WorkspaceOfUser(workspace) is not { } found)
            return WorkspaceNotFound();

        return await workspaces.AddMember(found, request.Validated<string>("email")!) is { } member
            ? users.Of(member)
            : Response.Json(new { error = "No account with this e-mail" }, StatusCode.UnprocessableContent);
    }


    [Endpoint(
        "Remove workspace member",
        Description = "Removes a member from a workspace, the current user included",
        OperationId = "removeWorkspaceMember")]
    [NoContentResponse("The member is removed")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Workspace not found"}""",
        Description = "The workspace does not exist, or the current user or this user is not a member of it")]
    [RawResponse(
        Status = StatusCode.Conflict,
        Json = """{"error": "A workspace keeps at least one member"}""",
        Description = "This is the last member: a workspace is deleted, never left empty")]
    public async Task<Response> RemoveMember(Request request, long workspace, long user)
    {
        if (await WorkspaceOfUser(workspace) is not { } found || !await workspaces.IsMember(user, found.Id))
            return WorkspaceNotFound();

        var removedKeys = await keys.CreatedBy(found.Id, user);
        if (!await workspaces.RemoveMember(found, user))
            return Response.Json(new { error = "A workspace keeps at least one member" }, StatusCode.Conflict);

        foreach (var key in removedKeys)
            await devices.DisconnectKey(key.Id, "revoked");

        return Response.NoContent();
    }


    static Response IconResponse(Favicon icon)
    {
        var response = icon.File is { } file ? Response.File(file) : new Response(StatusCode.Ok, icon.Text);
        return response.WithHeaders(
            new Dictionary<string, string>
            {
                ["Content-Type"] = icon.Type,
                // Its address changes with the icon (see WorkspaceResource): a cached one never goes stale
                ["Cache-Control"] = "private, max-age=31536000, immutable",
                ["X-Content-Type-Options"] = "nosniff",
                ["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; sandbox",
            });
    }


    Task<Workspace?> WorkspaceOfUser(long workspace) => workspaces.FindFor(CurrentUserId(authentication), workspace);


    static Response WorkspaceNotFound() => Response.Json(new { error = "Workspace not found" }, StatusCode.NotFound);
}
