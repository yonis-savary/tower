using System.Security.Cryptography;
using System.Text;
using App.Models;
using App.Push;

namespace App.Security;

// TODO(ROADMAP step 11): the tokens a user creates, and the authentication of the MCP server by them
public sealed class ApiTokenService
{
    public const string ScopeRead = "read";
    public const string ScopeWrite = "write";

    const string Prefix = "tower_";

    // A read token living as long as one run of the handler, for it to read the workspace through the MCP server.
    // Returns the row and the value given to the handler, only its hash being stored
    public async Task<(ApiToken Token, string Value)> CreateForLiveHandler(LiveHandler handler, DateTime expiresAt)
    {
        var value = Prefix + Base64Url.Encode(RandomNumberGenerator.GetBytes(32));
        var token = await new ApiToken
        {
            User = handler.User,
            Workspace = handler.Workspace,
            Name = $"Live handler {handler.Name}",
            TokenHash = Hash(value),
            Scope = ScopeRead,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = expiresAt,
            LiveHandler = handler.Id,
        }.SaveAsync();

        return (token, value);
    }

    public Task Revoke(ApiToken token) => ApiToken.DeleteIdAsync(token.Id);

    // Those of a run that never ended, the process stopped in the middle
    public Task PurgeExpiredLiveHandlerTokens() =>
        ApiToken.Delete()
            .Where("live_handler", null, "<>")
            .Where("expires_at", DateTime.UtcNow, "<")
            .ExecuteAsync();

    // A 256-bit random value needs no slow hash
    public static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
