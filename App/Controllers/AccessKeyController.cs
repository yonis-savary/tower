using System.Text;
using System.Text.Json.Nodes;
using App.Channels;
using App.Domain.AccessKeys;
using App.Domain.AccessKeys.Connector;
using App.Domain.Histories;
using App.Middlewares;
using App.Models;
using App.Requests.AccessKeys;
using App.Resources;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class AccessKeyController(
    Authentication authentication,
    AccessKeyService keys,
    ConnectorPackager connector,
    ConfigDownloadService downloads,
    DevicesChannel devices,
    HistoryService history,
    AccessKeyResource resource) : Controller
{
    // The answer of every route that gives a secret: the key, and the configuration to give to the connector
    const string ConfigExample =
        """{"config": {"tower_url": "ws://localhost:8081/devices", "client_id": "twr_abcdef", "secret": "abcdef"}}""";


    public override void Routes(Router router)
    {
        router.Group(
            "/api",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Get("/access-keys", List),
                Route.Post("/access-keys", Create),
                Route.Delete("/access-keys/{int:key}", Revoke),
                Route.Put("/access-keys/{int:key}/listen", UpdateListen),
                Route.Put("/access-keys/{int:key}/handlers", UpdateHandlers),
                Route.Post("/access-keys/{int:key}/secret", RotateSecret),
                Route.Post("/access-keys/{int:key}/connector", DownloadPreconfigured),
                Route.Post("/access-keys/{int:key}/download-links", CreateDownloadLink),
                Route.Get("/connector", Download),
            ]);

        // Called from a terminal: the single-use token is the authentication, not a session
        router.AddRoutes(Route.Get("/api/config-links/{token}", DownloadFromLink));
    }


    [Endpoint(
        "List access keys",
        Description = "The usable access keys of the current workspace, newest first",
        OperationId = "listAccessKeys")]
    [ResourceResponse(
        typeof(AccessKeyResource),
        IsArray = true,
        Description = "The access keys")]
    public async Task<object> List(Request request) => resource.Of(await keys.ListFor(await CurrentWorkspaceId()));


    [Endpoint(
        "Create access key",
        Description = "Creates an access key in the current workspace. The secret is only given by this answer",
        OperationId = "createAccessKey")]
    [ResourceResponse(
        typeof(AccessKeyResource),
        Key = "key",
        Json = ConfigExample,
        Status = StatusCode.Created,
        Description = "The key and its connector configuration")]
    public async Task<Response> Create(CreateAccessKeyRequest request)
    {
        var (key, secret) = await keys.Create(
            await CurrentWorkspaceId(),
            CurrentUserId(authentication),
            request.Validated<string>("name")!,
            ListenRequest.PatternsOf(request.Validated<object?>("listen")),
            HandlerRules.Normalize(request.Validated<object?>("handlers")));
        await history.Log(key.Workspace, "key.created", Named(key), user: CurrentUserId(authentication));

        return WithConfig(request, key, secret, StatusCode.Created);
    }


    [Endpoint(
        "Update handlers",
        Description = "Replaces the handler rules written into the configuration of this key. Gives it a new secret: the devices using it are disconnected, and need the new configuration",
        OperationId = "updateAccessKeyHandlers")]
    [ResourceResponse(
        typeof(AccessKeyResource),
        Key = "key",
        Json = ConfigExample,
        Description = "The key and its new connector configuration")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Access key not found"}""",
        Description = "No such usable key in the current workspace")]
    public async Task<Response> UpdateHandlers(UpdateHandlersRequest request, long key)
    {
        if (await keys.FindUsable(await CurrentWorkspaceId(), key) is not { } found)
            return KeyNotFound();

        var secret = await keys.SetHandlers(found, HandlerRules.Normalize(request.Validated<object?>("handlers")));
        await history.Log(found.Workspace, "key.handlers_updated", Named(found), user: CurrentUserId(authentication));
        await devices.DisconnectKey(found.Id, "secret_rotated");

        return WithConfig(request, found, secret);
    }


    [Endpoint(
        "Rotate secret",
        Description = "Gives a new secret to this key. The devices using it are disconnected, and need the new configuration",
        OperationId = "rotateAccessKeySecret")]
    [ResourceResponse(
        typeof(AccessKeyResource),
        Key = "key",
        Json = ConfigExample,
        Description = "The key and its new connector configuration")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Access key not found"}""",
        Description = "No such usable key in the current workspace")]
    public async Task<Response> RotateSecret(Request request, long key)
    {
        if (await keys.FindUsable(await CurrentWorkspaceId(), key) is not { } found)
            return KeyNotFound();

        var secret = await keys.RotateSecret(found);
        await history.Log(found.Workspace, "key.secret_rotated", Named(found), user: CurrentUserId(authentication));
        await devices.DisconnectKey(found.Id, "secret_rotated");

        return WithConfig(request, found, secret);
    }


    [Endpoint(
        "Create download link",
        Description = "A single-use link to download the configuration or the preconfigured connector from a terminal, without a session. Needs the secret, and expires after 15 minutes",
        OperationId = "createConfigDownloadLink")]
    [RawResponse(
        Status = StatusCode.Created,
        Json = """{"path": "/api/config-links/abcdef", "expires_at": "2026-11-17T22:15:00+00:00"}""",
        Description = "The path of the link, to append to the address of Tower")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Access key not found"}""",
        Description = "No such usable key in the current workspace, or wrong secret")]
    [RawResponse(
        Status = StatusCode.ServiceUnavailable,
        Json = """{"error": "Connector unavailable"}""",
        Description = "A connector is asked, and it was not built into this image")]
    public async Task<Response> CreateDownloadLink(CreateDownloadLinkRequest request, long key)
    {
        var secret = request.Validated<string>("secret")!;
        var format = request.Validated<string>("format")!;
        if (await keys.FindUsable(await CurrentWorkspaceId(), key) is not { } found
            || !keys.SecretMatches(found, secret))
            return KeyNotFound();
        if (format == ConfigDownloadService.FormatPyz && !connector.IsAvailable)
            return ConnectorUnavailable();

        var link = await downloads.Create(
            found,
            format,
            connector.ConfigFor(found, secret, connector.WebsocketUrl(request)));

        return Response.Json(
            new
            {
                path = $"/api/config-links/{link.Token}",
                expires_at = link.ExpiresAt,
            },
            StatusCode.Created);
    }


    [Endpoint(
        "Download from link",
        Description = "The configuration or the preconfigured connector behind a single-use link. Needs no session: the link only serves once",
        OperationId = "downloadFromConfigLink")]
    [RawResponse(
        MimeType = "application/octet-stream",
        Description = "tower-config.json or tower-connector.pyz")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Link not found"}""",
        Description = "Unknown, already used or expired link")]
    [RawResponse(
        Status = StatusCode.ServiceUnavailable,
        Json = """{"error": "Connector unavailable"}""",
        Description = "The connector was not built into this image")]
    public async Task<Response> DownloadFromLink(Request request, string token)
    {
        if (await downloads.Consume(token) is not { } link)
            return Response.Json(new { error = "Link not found" }, StatusCode.NotFound);

        if (link.Format == ConfigDownloadService.FormatJson)
            return Attachment(Encoding.UTF8.GetBytes(ConnectorPackager.Encode(link.Config)), "tower-config.json");
        if (!connector.IsAvailable)
            return ConnectorUnavailable();

        return Attachment(connector.WithEmbeddedConfig(link.Config), "tower-connector.pyz");
    }


    [Endpoint(
        "Revoke access key",
        Description = "Revokes a key of the current workspace and disconnects the devices using it",
        OperationId = "revokeAccessKey")]
    [NoContentResponse("The key is revoked")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Access key not found"}""",
        Description = "No such usable key in the current workspace")]
    public async Task<Response> Revoke(Request request, long key)
    {
        if (await keys.FindUsable(await CurrentWorkspaceId(), key) is not { } found)
            return KeyNotFound();

        await keys.Revoke(found);
        await history.Log(found.Workspace, "key.revoked", Named(found), user: CurrentUserId(authentication));
        await devices.DisconnectKey(found.Id, "revoked");

        return Response.NoContent();
    }


    [Endpoint(
        "Update listened events",
        Description = "Changes the patterns of the events sent to the devices using this key. Applies without reconnecting",
        OperationId = "updateAccessKeyListen")]
    [ResourceResponse(
        typeof(AccessKeyResource),
        Description = "The key")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Access key not found"}""",
        Description = "No such usable key in the current workspace")]
    public async Task<object> UpdateListen(ListenRequest request, long key)
    {
        if (await keys.FindUsable(await CurrentWorkspaceId(), key) is not { } found)
            return KeyNotFound();

        await keys.SetListen(found, request.Listen());

        return resource.Of(found);
    }


    [Endpoint(
        "Download connector",
        Description = "The Tower connector, to run with a configuration file",
        OperationId = "downloadConnector")]
    [RawResponse(
        MimeType = "application/octet-stream",
        Description = "tower-connector.pyz")]
    [RawResponse(
        Status = StatusCode.ServiceUnavailable,
        Json = """{"error": "Connector unavailable"}""",
        Description = "The connector was not built into this image")]
    public Response Download(Request request) =>
        connector.IsAvailable
            ? Response.Download(connector.ArchivePath, attachmentFile: "tower-connector.pyz")
            : ConnectorUnavailable();


    [Endpoint(
        "Download preconfigured connector",
        Description = "The Tower connector with this key embedded: it runs without a configuration file. Needs the secret given at creation",
        OperationId = "downloadPreconfiguredConnector")]
    [RawResponse(
        MimeType = "application/octet-stream",
        Description = "tower-connector-preconfigured.pyz")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Access key not found"}""",
        Description = "No such usable key in the current workspace, or wrong secret")]
    [RawResponse(
        Status = StatusCode.ServiceUnavailable,
        Json = """{"error": "Connector unavailable"}""",
        Description = "The connector was not built into this image")]
    public async Task<Response> DownloadPreconfigured(PreconfiguredConnectorRequest request, long key)
    {
        var secret = request.Validated<string>("secret")!;
        if (await keys.FindUsable(await CurrentWorkspaceId(), key) is not { } found
            || !keys.SecretMatches(found, secret))
            return KeyNotFound();
        if (!connector.IsAvailable)
            return ConnectorUnavailable();

        var config = connector.ConfigFor(found, secret, connector.WebsocketUrl(request));
        return Attachment(connector.WithEmbeddedConfig(config), "tower-connector-preconfigured.pyz");
    }


    Response WithConfig(Request request, AccessKey key, string secret, int status = StatusCode.Ok) =>
        Response.Json(
            new Dictionary<string, object?>
            {
                ["key"] = resource.Of(key),
                ["config"] = connector.ConfigFor(key, secret, connector.WebsocketUrl(request)),
            },
            status);


    // Holds a secret: no proxy or browser keeps it
    static Response Attachment(byte[] content, string filename) =>
        Response.Bytes(content, attachmentFile: filename)
            .WithHeaders(new Dictionary<string, string> { ["Cache-Control"] = "no-store" });


    static Dictionary<string, object?> Named(AccessKey key) => new() { ["name"] = key.Name };


    static Response KeyNotFound() => Response.Json(new { error = "Access key not found" }, StatusCode.NotFound);


    static Response ConnectorUnavailable() =>
        Response.Json(
            new { error = "Connector unavailable" },
            StatusCode.ServiceUnavailable);
}
