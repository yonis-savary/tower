using System.Text;
using App.Helpers;
using App.Models;
using App.Requests.Notifications;
using Cube.Core;
using Cube.Web.Http.Client;

namespace App.Infrastructure.Push;

// Sends one notification to the push service of a browser, signed with the VAPID keys. Replaced in the tests, which
// never wait between two attempts
public class PushSender : Component<PushSender>
{
    // A notification older than this is of no use: the push service drops it
    public const int TtlSeconds = 3600;


    // `message` is read by the service worker of the browser
    public virtual async Task<PushResult> Send(PushSubscription subscription, object message)
    {
        // Saved before the endpoint was restricted to push services: forgotten like an expired one
        if (!PushSubscriptionRequest.IsPushService(subscription.Endpoint))
            return new PushResult(410);

        var configuration = PushConfiguration.Resolve();
        var endpoint = new Uri(subscription.Endpoint);
        var encrypted = WebPushMessage.Encrypt(
            Encoding.UTF8.GetBytes(JsonPayload.Of(message)),
            subscription.P256dh,
            subscription.Auth,
            subscription.ContentEncoding);
        var token = Vapid.TokenFor(endpoint, configuration, DateTime.UtcNow);

        var headers = new Dictionary<string, string>(encrypted.Headers)
        {
            ["Content-Type"] = "application/octet-stream",
            ["TTL"] = TtlSeconds.ToString(),
            ["Urgency"] = "high",
        };
        if (subscription.ContentEncoding == WebPushMessage.AesGcm)
        {
            headers["Authorization"] = $"WebPush {token}";
            headers["Crypto-Key"] = $"{headers["Crypto-Key"]};p256ecdsa={configuration.PublicKey}";
        }
        else
            headers["Authorization"] = $"vapid t={token}, k={configuration.PublicKey}";

        using var fetcher = new PushServiceFetcher();
        var result = await fetcher.Send(new HttpFetchRequest("POST", endpoint, headers, encrypted.Body));
        if (result.Response is not { } response)
            return new PushResult(0);

        var retryAfter =
            response.Headers.TryGetValue("Retry-After", out var value) && int.TryParse(value, out var seconds)
                ? seconds
                : (int?)null;
        return new PushResult(response.Status, retryAfter);
    }


    public virtual Task Wait(int seconds) => Task.Delay(TimeSpan.FromSeconds(seconds));
}
