using App.Domain.Histories;
using App.Domain.Webhooks;
using App.Middlewares;
using App.Requests;
using App.Resources;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class WebhookController(
    Authentication authentication,
    WebhookService webhooks,
    HistoryService history,
    WebhookResource resource,
    WebhookCallResource calls,
    RefusedWebhookCallResource refusedCalls) : Controller
{
    const int RecentLimit = 15;

    static readonly IReadOnlyDictionary<string, (int Status, string? Error)> CallResponses = new Dictionary<string, (int, string?)>
    {
        [WebhookService.CallAccepted] = (StatusCode.NoContent, null),
        [WebhookService.CallUnauthorized] = (StatusCode.Unauthorized, "Invalid secret or signature"),
        [WebhookService.CallDisabled] = (StatusCode.Forbidden, "Webhook disabled"),
        [WebhookService.CallInvalid] = (StatusCode.UnprocessableContent, "The body must be empty or a JSON object of 32 KiB at most"),
        [WebhookService.CallExpired] = (StatusCode.Gone, "Beacon expired"),
        [WebhookService.CallThrottled] = (StatusCode.TooManyRequests, "Too many calls : 60 a minute at most"),
    };

    public override void Routes(Router router)
    {
        router.Group("/api", [typeof(IsAuthenticated)], routes: [
            Route.Get("/webhooks", List),
            Route.Get("/webhooks/refused-calls", RefusedCalls),
            Route.Post("/webhooks", Create),
            Route.Put("/webhooks/{int:webhook}", Update),
            Route.Delete("/webhooks/{int:webhook}", Delete),
            Route.Post("/webhooks/{int:webhook}/secret", RegenerateSecret),
            Route.Get("/webhooks/{int:webhook}/calls", Calls),
        ]);

        // Called by external services: authenticated by the secret of the webhook, not by a session
        router.AddRoutes(Route.Post("/api/hooks/{uuid:uuid}", Receive));
    }

    [Endpoint("List webhooks", Description = "The webhooks of the current workspace, oldest first", OperationId = "listWebhooks")]
    [ResourceResponse(typeof(WebhookResource), IsArray = true, Description = "The webhooks")]
    public async Task<object> List(Request request) => resource.Of(await webhooks.ListFor(await CurrentWorkspaceId()));

    [Endpoint("Create webhook", Description = "Creates an enabled webhook in the current workspace, secured unless `secured` is false : this choice cannot change. The secret is only given by this answer, null for an unsecured webhook", OperationId = "createWebhook")]
    [RawResponse(Status = StatusCode.Created, Json = """{"webhook": {"id": 1, "name": "CI", "uuid": "5f0c3a52-8d1e-4b7a-9f62-2c4d8e1a7b90", "events": ["deploy.finished"], "enabled": true, "secured": true, "created_at": "2026-12-01T10:00:00+01:00", "last_called_at": "2026-12-01T10:00:00+01:00"}, "secret": "whsec_abcdef"}""", Description = "The webhook and its secret")]
    public async Task<Response> Create(CreateWebhookRequest request)
    {
        var (webhook, secret) = await webhooks.Create(
            await CurrentWorkspaceId(),
            request.Validated<string>("name")!,
            request.Events(),
            request.Validated<bool?>("secured") ?? true);
        await history.Log(webhook.Workspace, "webhook.created", new Dictionary<string, object?> { ["name"] = webhook.Name, ["secured"] = webhook.Secured }, user: CurrentUserId(authentication));

        return Response.Json(new { webhook = resource.Of(webhook), secret }, StatusCode.Created);
    }

    [Endpoint("Update webhook", Description = "Changes the name, the triggered events and the state of a webhook of the current workspace", OperationId = "updateWebhook")]
    [ResourceResponse(typeof(WebhookResource), Description = "The webhook")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Webhook not found"}""", Description = "No such webhook in the current workspace")]
    public async Task<object> Update(UpdateWebhookRequest request, long webhook)
    {
        if (await webhooks.Find(await CurrentWorkspaceId(), webhook) is not { } found)
            return NotFound();

        var wasEnabled = found.Enabled;
        var enabled = request.Validated<bool>("enabled");
        await webhooks.Update(found, request.Validated<string>("name")!, request.Events(), enabled);

        if (wasEnabled != enabled)
            await history.Log(found.Workspace, enabled ? "webhook.enabled" : "webhook.disabled", Named(found.Name), user: CurrentUserId(authentication));

        return resource.Of(found);
    }

    [Endpoint("Delete webhook", Description = "Deletes a webhook of the current workspace and the trace of its calls. The events it triggered stay in the history", OperationId = "deleteWebhook")]
    [NoContentResponse("The webhook is deleted")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Webhook not found"}""", Description = "No such webhook in the current workspace")]
    public async Task<Response> Delete(Request request, long webhook)
    {
        if (await webhooks.Find(await CurrentWorkspaceId(), webhook) is not { } found)
            return NotFound();

        await webhooks.Delete(found);
        await history.Log(found.Workspace, "webhook.deleted", Named(found.Name), user: CurrentUserId(authentication));

        return Response.NoContent();
    }

    [Endpoint("Regenerate webhook secret", Description = "Gives a webhook of the current workspace a new secret : the previous one stops working at once", OperationId = "regenerateWebhookSecret")]
    [RawResponse(Json = """{"secret": "whsec_abcdef"}""", Description = "The new secret, only given by this answer")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Webhook not found"}""", Description = "No such webhook in the current workspace")]
    [RawResponse(Status = StatusCode.Conflict, Json = """{"error": "Unsecured webhook"}""", Description = "The webhook was created without a secret")]
    public async Task<Response> RegenerateSecret(Request request, long webhook)
    {
        if (await webhooks.Find(await CurrentWorkspaceId(), webhook) is not { } found)
            return NotFound();
        if (!found.Secured)
            return Response.Json(new { error = "Unsecured webhook" }, StatusCode.Conflict);

        var secret = await webhooks.RegenerateSecret(found);
        await history.Log(found.Workspace, "webhook.secret_regenerated", Named(found.Name), user: CurrentUserId(authentication));

        return Response.Json(new { secret });
    }

    [Endpoint("List webhook calls", Description = "The calls received by a webhook of the current workspace, newest first, by pages of 50", OperationId = "listWebhookCalls")]
    [ResourceResponse(typeof(WebhookCallResource), IsArray = true, Description = "The calls older than `before`, or the latest ones")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Webhook not found"}""", Description = "No such webhook in the current workspace")]
    public async Task<object> Calls(HistoryRequest request, long webhook)
    {
        if (await webhooks.Find(await CurrentWorkspaceId(), webhook) is not { } found)
            return NotFound();

        return calls.Of(await webhooks.Calls(found, request.Validated<long?>("before")));
    }

    [Endpoint("List refused webhook calls", Description = "The last calls refused by the webhooks of the current workspace, newest first", OperationId = "listRefusedWebhookCalls")]
    [ResourceResponse(typeof(RefusedWebhookCallResource), IsArray = true, Description = "The last 15 refused calls")]
    public async Task<object> RefusedCalls(Request request) =>
        refusedCalls.Of(await webhooks.RefusedCalls(await CurrentWorkspaceId(), RecentLimit));

    [Endpoint("Call webhook", Description = "Triggers the events of a webhook, with the body as payload. Authenticated by the secret in X-Tower-Secret, or by a signature of the body in X-Hub-Signature-256 or X-Hub-Signature (sha256=<HMAC-SHA256>). An unsecured webhook needs neither", OperationId = "callWebhook")]
    [NoContentResponse("The events are triggered")]
    [RawResponse(Status = StatusCode.Unauthorized, Json = """{"error": "Invalid secret or signature"}""", Description = "Missing or wrong secret or signature")]
    [RawResponse(Status = StatusCode.Forbidden, Json = """{"error": "Webhook disabled"}""", Description = "The webhook is disabled")]
    [RawResponse(Status = StatusCode.NotFound, Json = """{"error": "Webhook not found"}""", Description = "No such webhook")]
    [RawResponse(Status = StatusCode.UnprocessableContent, Json = """{"error": "The body must be empty or a JSON object of 32 KiB at most"}""", Description = "Invalid body")]
    public async Task<Response> Receive(Request request, string uuid)
    {
        if (await webhooks.FindByUuid(uuid) is not { } webhook)
            return NotFound();

        var (status, error) = CallResponses[(await webhooks.Receive(webhook, request)).Status];
        return error is null ? Response.NoContent() : Response.Json(new { error }, status);
    }

    static Dictionary<string, object?> Named(string name) => new() { ["name"] = name };

    static Response NotFound() => Response.Json(new { error = "Webhook not found" }, StatusCode.NotFound);
}
