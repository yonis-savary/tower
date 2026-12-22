using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Cube.Core;
using Cube.Env;
using Cube.Env.Caches;
using Cube.Web.Http.Client;

namespace App.Infrastructure.Favicons;

// Shared: the fetchers keep their connections open across requests
[Shared]
public sealed partial class FaviconService : Component<FaviconService>
{
    const int MaxCandidates = 4;

    readonly FaviconPageFetcher pages = new();
    readonly FaviconImageFetcher images = new();

    sealed record CachedFavicon(string? Type, string? File);


    // The favicon of the site a link points to, read once a month; null when the site has none or cannot be reached
    public async Task<Favicon?> Of(string url)
    {
        if (OriginOf(url) is not { } origin)
            return null;

        var cache = Cache.Instance.Child("favicons");
        var key = Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(origin)));
        if (await cache.GetAsync<CachedFavicon>(key) is { } cached)
            return cached.Type is null ? null : new Favicon(cached.Type, File: cached.File);

        var discovered = await Discover(origin);
        var storage = Storage.Instance.Child("Favicons");
        if (discovered is { } image)
            storage.Write(key, image.Body);

        // A site without icon is asked again the next day, not on every page shown
        await cache.SetAsync(
            key,
            discovered is { } found
                ? new CachedFavicon(found.Type, storage.GetPath(key))
                : new CachedFavicon(null, null),
            discovered is null ? TimeSpan.FromDays(1) : TimeSpan.FromDays(31));

        return discovered is { } icon ? new Favicon(icon.Type, File: storage.GetPath(key)) : null;
    }


    public static string? OriginOf(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https")
                                                                   || address.Host == "")
            return null;

        return
            $"{address.Scheme}://{address.Host.ToLowerInvariant()}{(address.IsDefaultPort ? "" : $":{address.Port}")}";
    }


    async Task<(string Type, byte[] Body)?> Discover(string origin)
    {
        var candidates = (await DeclaredIcons(origin)).Append($"{origin}/favicon.ico")
            .Distinct()
            .Take(MaxCandidates);

        foreach (var candidate in candidates)
        {
            if (await Download(candidate) is { } favicon)
                return favicon;
        }

        return null;
    }


    // The icons the home page declares, `icon` before `apple-touch-icon`
    async Task<IReadOnlyList<string>> DeclaredIcons(string origin)
    {
        var home = new Uri($"{origin}/");
        var page = await pages.Get(home.ToString());
        if (!page.IsSuccess || page.Response.Status != 200 || page.Response.Body.Length == 0)
            return [];

        var icons = new List<string>();
        var touchIcons = new List<string>();
        foreach (Match link in LinkTag().Matches(page.Response.Text))
        {
            var attributes = AttributesOf(link.Value);
            var href = attributes.GetValueOrDefault("href")?.Trim() ?? "";
            var rels = (attributes.GetValueOrDefault("rel") ?? "").ToLowerInvariant()
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var list = rels.Contains("icon") ? icons : rels.Contains("apple-touch-icon") ? touchIcons : null;
            if (href == "" || list is null)
                continue;

            var resolved = href.StartsWith("data:", StringComparison.Ordinal)
                ? href
                : HttpFetcher.ResolveUrl(home, href)?.ToString();
            if (resolved is not null)
                list.Add(resolved);
        }

        return [.. icons, .. touchIcons];
    }


    async Task<(string Type, byte[] Body)?> Download(string url)
    {
        var body = DataUri().Match(url) is { Success: true } data ? DataOf(data) : await Downloaded(url);
        if (body is null || body.Length == 0 || body.Length > FaviconImageFetcher.MaxImageBytes)
            return null;

        return ImageTypes.Of(body) is { } type ? (type, body) : null;
    }


    async Task<byte[]?> Downloaded(string url)
    {
        var result = await images.Get(url);
        return result.IsSuccess && result.Response.Status == 200 ? result.Response.Body : null;
    }


    static byte[]? DataOf(Match data)
    {
        if (!data.Groups[2].Success)
            return Encoding.UTF8.GetBytes(Uri.UnescapeDataString(data.Groups[3].Value));

        var decoded = new byte[data.Groups[3].Value.Length];
        return Convert.TryFromBase64String(data.Groups[3].Value, decoded, out var length) ? decoded[..length] : null;
    }


    static Dictionary<string, string> AttributesOf(string tag)
    {
        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match attribute in Attribute().Matches(tag))
        {
            var value = attribute.Groups[2].Success ? attribute.Groups[2].Value :
                attribute.Groups[3].Success ? attribute.Groups[3].Value : attribute.Groups[4].Value;
            attributes.TryAdd(attribute.Groups[1].Value, WebUtility.HtmlDecode(value));
        }

        return attributes;
    }


    [GeneratedRegex(@"<link\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LinkTag();


    // name="value", name='value' or name=value
    [GeneratedRegex(@"([a-zA-Z_:][-a-zA-Z0-9_:.]*)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'>]+))")]
    private static partial Regex Attribute();


    [GeneratedRegex(@"^data:([^;,]+)(;base64)?,(.*)$", RegexOptions.Singleline)]
    private static partial Regex DataUri();
}
