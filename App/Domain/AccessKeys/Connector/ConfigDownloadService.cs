using System.Security.Cryptography;
using System.Text.Json.Nodes;
using App.Models;
using Cube.Security;

namespace App.Domain.AccessKeys.Connector;

public sealed record ConfigDownloadLink(string Token, DateTime ExpiresAt);

public sealed record ConsumedConfigDownload(string Format, JsonObject Config);

// Single-use links to download a configuration from a terminal (`curl`), without a session. The link carries the
// configuration with its secret: it is encrypted with APP_KEY, only the hash of its token is stored, it expires
// quickly and serves once. Rotating or revoking the key drops its links
public sealed class ConfigDownloadService
{
    public const string FormatJson = "json";
    public const string FormatPyz = "pyz";
    public static readonly IReadOnlyList<string> Formats = [FormatJson, FormatPyz];
    public const int LifetimeMinutes = 15;


    // The token is only given back here: it cannot be read afterwards
    public async Task<ConfigDownloadLink> Create(AccessKey key, string format, JsonObject config)
    {
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var expiresAt = DateTime.UtcNow.AddMinutes(LifetimeMinutes);

        await new ConfigDownload
        {
            AccessKey = key.Id,
            TokenHash = AccessKeyService.HashSecret(token),
            Format = format,
            Payload = Encryption.Encrypt(config.ToJsonString()),
            ExpiresAt = expiresAt,
            CreatedAt = DateTime.UtcNow,
        }.SaveAsync();

        return new ConfigDownloadLink(token, expiresAt);
    }


    // Marks the link used before giving its content: two calls at once cannot both get it. Null for an unknown,
    // used or expired link
    public async Task<ConsumedConfigDownload?> Consume(string token)
    {
        if (await ConfigDownload.FindWhereAsync(
                new Dictionary<string, object?> { ["token_hash"] = AccessKeyService.HashSecret(token) }) is not
            { } link)
            return null;

        var now = DateTime.UtcNow;
        var claimed = await ConfigDownload.Update()
            .Set("used_at", now)
            .Where("id", link.Id)
            .Where("used_at", null)
            .Where("expires_at", now, ">")
            .ExecuteAsync();
        if (claimed != 1)
            return null;

        // The secret is not kept once served
        await ConfigDownload.Update()
            .Set("payload", "")
            .Where("id", link.Id)
            .ExecuteAsync();

        return new ConsumedConfigDownload(link.Format, (JsonObject)JsonNode.Parse(Encryption.Decrypt(link.Payload))!);
    }


    public void PurgeExpired() =>
        ConfigDownload.Delete()
            .Where("expires_at", DateTime.UtcNow, "<")
            .Or()
            .Where("used_at", null, "<>")
            .Execute();
}
