using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using App.Models;

namespace App.Domain.AccessKeys;

public sealed class AccessKeyService
{
    // `*` matches any sequence of characters, dots included, as fnmatch() does
    public bool Listens(IEnumerable<string> listen, string @event) =>
        listen.Any(pattern => Regex.IsMatch(@event, "^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.Singleline));

    // A key stops working with its creator: once disabled, or no longer a member of the workspace
    public async Task<bool> CreatorAllows(AccessKey key)
    {
        if (key.CreatedBy is not { } creatorId)
            return true;

        return await User.FindAsync(creatorId) is { DisabledAt: null }
            && await WorkspaceMember.ExistsWhereAsync(new Dictionary<string, object?> { ["user"] = creatorId, ["workspace"] = key.Workspace });
    }

    // A 256-bit random secret needs no slow hash
    public static string HashSecret(string secret) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    public bool SecretMatches(AccessKey key, string secret) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(HashSecret(secret)), Encoding.ASCII.GetBytes(key.SecretHash));

    public async Task<AccessKey?> Authenticate(string clientId, string secret)
    {
        var key = await AccessKey.FindWhereAsync(new Dictionary<string, object?> { ["client_id"] = clientId });
        return key is { RevokedAt: null } && SecretMatches(key, secret) && await CreatorAllows(key) ? key : null;
    }

    // The usable keys this member created in the workspace
    public Task<IReadOnlyList<AccessKey>> CreatedBy(long workspace, long user) =>
        AccessKey.Select()
            .Where("workspace", workspace)
            .Where("created_by", user)
            .Where("revoked_at", null)
            .FetchAsync();

    public async Task Revoke(AccessKey key)
    {
        key.RevokedAt = DateTime.UtcNow;
        await key.SaveAsync();
        await ConfigDownload.Delete().Where("access_key", key.Id).ExecuteAsync();
    }

    public Task MarkUsed(AccessKey key)
    {
        key.LastUsedAt = DateTime.UtcNow;
        return key.SaveAsync();
    }
}
