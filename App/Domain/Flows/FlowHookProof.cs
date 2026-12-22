using System.Security.Cryptography;
using System.Text;
using Cube.Web.Http;

namespace App.Domain.Flows;

// The secret as is, or a signature of the body made with it: GitHub sends X-Hub-Signature-256, Bitbucket X-Hub-Signature
public static class FlowHookProof
{
    public const string HeaderSecret = "X-Tower-Secret";

    public static readonly IReadOnlyList<string> HeadersSignature = ["X-Hub-Signature-256", "X-Hub-Signature"];


    public static bool Proves(Request request, string secret)
    {
        if (request.GetHeader(HeaderSecret) is { } given)
            return FixedTimeEquals(secret, given.Trim());

        foreach (var header in HeadersSignature)
        {
            if (request.GetHeader(header) is not { } signature)
                continue;

            var expected = "sha256="
                           + Convert.ToHexStringLower(
                               HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), request.RawBody));
            return FixedTimeEquals(expected, signature.Trim().ToLowerInvariant());
        }

        return false;
    }


    static bool FixedTimeEquals(string expected, string given) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(given));
}
