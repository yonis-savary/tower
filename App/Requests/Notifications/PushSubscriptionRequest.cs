using System.Text.RegularExpressions;
using App.Infrastructure.Push;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Notifications;

// A PushSubscription of the browser, as toJSON() gives it, plus its content encoding
public sealed partial class PushSubscriptionRequest : Request
{
    // The push services of the browsers: any other address would make Tower send requests where a user tells it to
    public static readonly IReadOnlyList<string> PushServiceHosts =
        ["fcm.googleapis.com", ".push.services.mozilla.com", ".push.apple.com", ".notify.windows.com"];


    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["endpoint"] = EndpointRule(),
                ["keys"] = Param.Object(
                    new()
                    {
                        ["p256dh"] = Param.String()
                            .WithValueCondition(
                                key => P256dhPattern().IsMatch((string)key!),
                                "{key} must be a base64url key"),
                        ["auth"] = Param.String()
                            .WithValueCondition(
                                key => AuthPattern().IsMatch((string)key!),
                                "{key} must be a base64url key"),
                    }),
                ["content_encoding"] = Param.String().InArray([WebPushMessage.Aes128Gcm, WebPushMessage.AesGcm]),
            });


    public static Param EndpointRule() =>
        Param.String()
            .WithValueCondition(
                endpoint => ((string)endpoint!).Length <= 500 && IsPushService((string)endpoint),
                "{key} must be the https address of a browser push service, 500 characters at most");


    public static bool IsPushService(string endpoint)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps
                                                                    || !url.IsDefaultPort)
            return false;

        var host = url.Host.ToLowerInvariant();
        return PushServiceHosts.Any(allowed =>
            host == allowed || (allowed.StartsWith('.') && host.EndsWith(allowed, StringComparison.Ordinal)));
    }


    public string Key(string name) => (string)((IReadOnlyDictionary<string, object?>)Validated("keys")!)[name]!;


    [GeneratedRegex("^[A-Za-z0-9_-]{1,200}={0,2}$")]
    private static partial Regex P256dhPattern();


    [GeneratedRegex("^[A-Za-z0-9_-]{1,100}={0,2}$")]
    private static partial Regex AuthPattern();
}
