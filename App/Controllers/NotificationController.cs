using App.Domain.Notifications;
using App.Middlewares;
using App.Requests.Notifications;
using App.Resources;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class NotificationController(
    Authentication authentication,
    PushService push,
    PushSubscriptionResource subscriptionResource) : Controller
{
    public override void Routes(Router router) =>
        router.Group(
            "/api",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Get("/push", Configuration),
                Route.Get("/push/subscriptions", ListSubscriptions),
                Route.Put("/push/subscriptions", SaveSubscription),
                Route.Post("/push/subscriptions/claim", ClaimBrowser),
                Route.Delete("/push/subscriptions/{int:subscription}", DeleteSubscription),
                Route.Post("/push/subscriptions/{int:subscription}/test", TestSubscription),
            ]);


    [Endpoint(
        "Push configuration",
        Description = "Whether this server can send push notifications, and the public VAPID key a browser subscribes with",
        OperationId = "getPushConfiguration")]
    [RawResponse(
        Json = """{"enabled": true, "public_key": "BEl62iUYgUivxIkv69yViEuiBIa-Ib9-SkvMeAtA3LFgDzkrxZJjSgSnfckjBJuBkr3qBUYIHBQFLXYp5Nksh8U"}""",
        NullableKeys = ["public_key"],
        Description = "public_key is null when push notifications are not set up")]
    public object Configuration(Request request) =>
        new
        {
            enabled = push.IsEnabled,
            public_key = push.PublicKey,
        };


    [Endpoint(
        "List push subscriptions",
        Description = "The browsers where the user enabled the push notifications of the current workspace, oldest first",
        OperationId = "listPushSubscriptions")]
    [ResourceResponse(
        typeof(PushSubscriptionResource),
        IsArray = true,
        Description = "The subscriptions")]
    public async Task<object> ListSubscriptions(Request request) =>
        subscriptionResource.Of(await push.SubscriptionsOf(await CurrentWorkspaceId(), CurrentUserId(authentication)));


    [Endpoint(
        "Save push subscription",
        Description = "Enables the push notifications of the current workspace on this browser, or updates its subscription there. What another user enabled on this browser is dropped",
        OperationId = "savePushSubscription")]
    [ResourceResponse(
        typeof(PushSubscriptionResource),
        Description = "The subscription")]
    [RawResponse(
        Status = StatusCode.Conflict,
        Json = """{"error": "Push notifications are not set up"}""",
        Description = "No VAPID keys on this server")]
    public async Task<object> SaveSubscription(PushSubscriptionRequest request)
    {
        if (!push.IsEnabled)
            return Response.Json(new { error = "Push notifications are not set up" }, StatusCode.Conflict);

        return subscriptionResource.Of(
            await push.SaveSubscription(
                await CurrentWorkspaceId(),
                CurrentUserId(authentication),
                request.Validated<string>("endpoint")!,
                request.Key("p256dh"),
                request.Key("auth"),
                request.Validated<string>("content_encoding")!,
                request.GetHeader("User-Agent")));
    }


    [Endpoint(
        "Claim browser",
        Description = "Sent each time Tower opens: drops what another user enabled on this browser, which now belongs to the user logged in",
        OperationId = "claimPushBrowser")]
    [NoContentResponse("The browser belongs to the user")]
    public async Task<Response> ClaimBrowser(PushClaimRequest request)
    {
        await push.ClaimBrowser(CurrentUserId(authentication), request.Validated<string>("endpoint")!);
        return Response.NoContent();
    }


    [Endpoint(
        "Delete push subscription",
        Description = "Stops the push notifications of the current workspace on one browser of the user",
        OperationId = "deletePushSubscription")]
    [NoContentResponse("The subscription is deleted")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Subscription not found"}""",
        Description = "No such subscription of the user in the current workspace")]
    public async Task<Response> DeleteSubscription(Request request, long subscription)
    {
        if (await push.FindSubscription(await CurrentWorkspaceId(), CurrentUserId(authentication), subscription) is not
            { } found)
            return SubscriptionNotFound();

        await push.DeleteSubscription(found);
        return Response.NoContent();
    }


    [Endpoint(
        "Test push subscription",
        Description = "Sends a notification to one browser of the user. A browser that dropped its subscription is deleted",
        OperationId = "testPushSubscription")]
    [NoContentResponse("The browser accepted the notification")]
    [RawResponse(
        Status = StatusCode.NotFound,
        Json = """{"error": "Subscription not found"}""",
        Description = "No such subscription of the user in the current workspace")]
    [RawResponse(
        Status = StatusCode.BadGateway,
        Json = """{"error": "The push service refused the notification"}""",
        Description = "The push service of the browser refused it")]
    public async Task<Response> TestSubscription(PushTestRequest request, long subscription)
    {
        if (await push.FindSubscription(await CurrentWorkspaceId(), CurrentUserId(authentication), subscription) is not
            { } found)
            return SubscriptionNotFound();

        if (!push.IsEnabled || !await push.SendTest(
                found,
                request.Validated<string>("title")!,
                request.Validated<string>("body") ?? ""))
            return Response.Json(new { error = "The push service refused the notification" }, StatusCode.BadGateway);

        return Response.NoContent();
    }


    static Response SubscriptionNotFound() =>
        Response.Json(
            new { error = "Subscription not found" },
            StatusCode.NotFound);
}
