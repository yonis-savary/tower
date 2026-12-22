using System.Security.Cryptography;
using System.Text;
using App.Helpers;

namespace App.Infrastructure.Push;

// The signature of Tower on a notification (RFC 8292): a JWT for the origin of the push service
public static class Vapid
{
    // At most 24 hours, as the push services ask
    static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);


    public static (string PublicKey, string PrivateKey) CreateKeys()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var parameters = key.ExportParameters(true);
        return (Base64Url.Encode(WebPushMessage.PublicKeyOf(parameters)), Base64Url.Encode(parameters.D));
    }


    public static string TokenFor(Uri endpoint, PushConfiguration configuration, DateTime now)
    {
        using var key = ECDsa.Create(
            new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                D = Base64Url.Decode(configuration.PrivateKey!),
                Q = WebPushMessage.PointOf(Base64Url.Decode(configuration.PublicKey!)),
            });

        var header = Base64Url.Encode(Encoding.UTF8.GetBytes("""{"typ":"JWT","alg":"ES256"}"""));
        var claims = Base64Url.Encode(
            Encoding.UTF8.GetBytes(
                JsonPayload.Of(
                    new
                    {
                        aud = endpoint.GetLeftPart(UriPartial.Authority),
                        exp = new DateTimeOffset(now + Lifetime).ToUnixTimeSeconds(),
                        sub = configuration.Subject,
                    })));
        // .NET signs ES256 as r || s, the form a JWT wants
        var signature = key.SignData(Encoding.ASCII.GetBytes($"{header}.{claims}"), HashAlgorithmName.SHA256);

        return $"{header}.{claims}.{Base64Url.Encode(signature)}";
    }
}
