using System.Security.Cryptography;
using System.Text;
using App.Domain.Workspaces;
using App.Models;
using App.Push;
using Cube.Data;

namespace App.Security;

// The tokens a user creates for an agent, one workspace each, and those a live handler reads with during a run.
// Only their hash is stored: the value is given once, at creation
public sealed class ApiTokenService(WorkspaceService workspaces)
{
    public const string ScopeRead = "read";
    public const string ScopeWrite = "write";

    public static readonly IReadOnlyList<string> Scopes = [ScopeRead, ScopeWrite];

    const string Prefix = "tower_";

    public Task<(ApiToken Token, string Value)> Create(long user, long workspace, string name, string scope, int? expiresInDays) =>
        Issue(user, workspace, name, scope, expiresInDays is { } days ? DateTime.UtcNow.AddDays(days) : null, null);

    // A read token living as long as one run of the handler, for it to read the workspace through the MCP server
    public Task<(ApiToken Token, string Value)> CreateForLiveHandler(LiveHandler handler, DateTime expiresAt) =>
        Issue(handler.User, handler.Workspace, $"Live handler {handler.Name}", ScopeRead, expiresAt, handler.Id);

    async Task<(ApiToken Token, string Value)> Issue(long user, long workspace, string name, string scope, DateTime? expiresAt, long? liveHandler)
    {
        var value = Prefix + Base64Url.Encode(RandomNumberGenerator.GetBytes(32));
        var token = await new ApiToken
        {
            User = user,
            Workspace = workspace,
            Name = name,
            TokenHash = Hash(value),
            Scope = scope,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = expiresAt,
            LiveHandler = liveHandler,
        }.SaveAsync();

        return (token, value);
    }

    // The tokens of the user, newest first
    public Task<Bunch<ApiToken>> ListFor(long user, long workspace) =>
        ApiToken.Select()
            .Where("user", user)
            .Where("workspace", workspace)
            .Where("live_handler", null)
            .Order("id", "DESC")
            .ToBunchAsync();

    // The tokens of every member, oldest first
    public Task<Bunch<ApiToken>> ListForWorkspace(long workspace) =>
        ApiToken.Select()
            .Where("workspace", workspace)
            .Where("live_handler", null)
            .Order("id", "ASC")
            .ToBunchAsync();

    public Task<ApiToken?> Find(long user, long workspace, long id) =>
        ApiToken.Select()
            .Where("id", id)
            .Where("user", user)
            .Where("workspace", workspace)
            .Where("live_handler", null)
            .FirstAsync();

    public Task Revoke(ApiToken token) => ApiToken.DeleteIdAsync(token.Id);

    // Those of a run that never ended, the process stopped in the middle
    public Task PurgeExpiredLiveHandlerTokens() =>
        ApiToken.Delete()
            .Where("live_handler", null, "<>")
            .Where("expires_at", DateTime.UtcNow, "<")
            .ExecuteAsync();

    // The token of this value, while it has not expired and its user is active and still a member of its workspace
    public async Task<ApiToken?> Authenticate(string value)
    {
        if (await ApiToken.Select().Where("token_hash", Hash(value)).FirstAsync() is not { } token)
            return null;

        var now = DateTime.UtcNow;
        if (token.ExpiresAt is { } expiresAt && expiresAt <= now)
            return null;
        if (await User.FindAsync(token.User) is not { DisabledAt: null } || !await workspaces.IsMember(token.User, token.Workspace))
            return null;

        token.LastUsedAt = now;
        return await token.SaveAsync();
    }

    public async Task<bool> IsBlocked(ApiToken token) => await McpAccessOf(token) == WorkspaceService.McpBlocked;

    // A write token only writes in a workspace open to writing
    public async Task<bool> CanWrite(ApiToken token) =>
        token.Scope == ScopeWrite && await McpAccessOf(token) == WorkspaceService.McpWrite;

    static async Task<string> McpAccessOf(ApiToken token) => (await Workspace.FindAsync(token.Workspace))!.McpAccess;

    // A 256-bit random value needs no slow hash
    public static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
