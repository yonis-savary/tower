using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using App.Domain.AccessKeys.Connector;
using App.Models;
using Cube.Data;

namespace App.Domain.AccessKeys;

public sealed partial class AccessKeyService
{
    public static readonly IReadOnlyList<string> ListenEverything = ["*"];
    public const int MaxListenPatterns = 20;


    [GeneratedRegex(@"^[a-z0-9_.*?-]{1,100}$")]
    public static partial Regex ListenPattern();


    // The usable keys of the workspace, newest first
    public Task<Bunch<AccessKey>> ListFor(long workspace) =>
        AccessKey.Select()
            .Where("workspace", workspace)
            .Where("revoked_at", null)
            .Order("id", "DESC")
            .ToBunchAsync();


    // The secret is only given back here: it cannot be read afterwards
    public async Task<(AccessKey Key, string Secret)> Create(
        long workspace,
        long? createdBy,
        string name,
        IEnumerable<string>? listen = null,
        IReadOnlyList<HandlerRule>? handlers = null)
    {
        var secret = NewSecret();
        var key = await new AccessKey
        {
            Workspace = workspace,
            CreatedBy = createdBy,
            Name = name,
            ClientId = "twr_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12)),
            SecretHash = HashSecret(secret),
            Listen = Unique(listen ?? ListenEverything),
            Handlers = HandlerRules.Encode(handlers ?? []),
            CreatedAt = DateTime.UtcNow,
        }.SaveAsync();

        return (key, secret);
    }


    public async Task<AccessKey?> FindUsable(long workspace, long id) =>
        await AccessKey.FindAsync(id) is { RevokedAt: null } key && key.Workspace == workspace ? key : null;


    public Task SetListen(AccessKey key, IEnumerable<string> listen)
    {
        key.Listen = Unique(listen);
        return key.SaveAsync();
    }


    // Gives a new secret: the configuration files given before no longer connect
    public Task<string> SetHandlers(AccessKey key, IReadOnlyList<HandlerRule> handlers)
    {
        key.Handlers = HandlerRules.Encode(handlers);
        return RotateSecret(key);
    }


    public IReadOnlyList<HandlerRule> HandlersOf(AccessKey key) => HandlerRules.Decode(key.Handlers);


    // Replaces the secret, and drops the download links holding the previous one
    public async Task<string> RotateSecret(AccessKey key)
    {
        var secret = NewSecret();
        key.SecretHash = HashSecret(secret);
        await key.SaveAsync();
        await ConfigDownload.Delete()
            .Where("access_key", key.Id)
            .ExecuteAsync();

        return secret;
    }


    static List<string> Unique(IEnumerable<string> listen) => [.. listen.Distinct()];


    static string NewSecret() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));


    // `*` matches any sequence of characters, dots included, as fnmatch() does
    public bool Listens(IEnumerable<string> listen, string @event) => listen.Any(pattern => Matches(pattern, @event));


    public static bool Matches(string pattern, string value) =>
        Regex.IsMatch(
            value,
            "^" + Regex.Escape(pattern)
                .Replace(@"\*", ".*")
                .Replace(@"\?", ".") + "$",
            RegexOptions.Singleline);


    // A key stops working with its creator: once disabled, or no longer a member of the workspace
    public async Task<bool> CreatorAllows(AccessKey key)
    {
        if (key.CreatedBy is not { } creatorId)
            return true;

        return await User.FindAsync(creatorId) is { DisabledAt: null }
               && await WorkspaceMember.ExistsWhereAsync(
                   new Dictionary<string, object?>
                   {
                       ["user"] = creatorId,
                       ["workspace"] = key.Workspace,
                   });
    }


    // A 256-bit random secret needs no slow hash
    public static string HashSecret(string secret) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));


    public bool SecretMatches(AccessKey key, string secret) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(HashSecret(secret)),
            Encoding.ASCII.GetBytes(key.SecretHash));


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
        await ConfigDownload.Delete()
            .Where("access_key", key.Id)
            .ExecuteAsync();
    }


    public Task MarkUsed(AccessKey key)
    {
        key.LastUsedAt = DateTime.UtcNow;
        return key.SaveAsync();
    }
}
