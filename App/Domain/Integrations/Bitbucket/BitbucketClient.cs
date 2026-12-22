using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using App.Helpers;
using Cube.Web.Http.Client;

namespace App.Domain.Integrations.Bitbucket;

// Bitbucket refused to read: the token lacks a scope for this resource
public sealed class BitbucketForbiddenException(string message) : Exception(message);

public sealed partial class BitbucketClient(string email, string token) : HttpFetcher
{
    public const string BaseUrl = "https://api.bitbucket.org/2.0";

    public override string UserAgent => "tower";


    // Null on a 404
    public async Task<JsonElement?> Read(string path, IReadOnlyDictionary<string, string>? query = null)
    {
        var response = await Call("GET", path, query);
        return response.Status switch
        {
            200 => JsonPayload.Parse(response.Text),
            404 => null,
            403 => throw new BitbucketForbiddenException(DescribeFailure(response.Status, path)),
            _ => throw new InvalidOperationException(DescribeFailure(response.Status, path)),
        };
    }


    // The body of a text answer (a diff), null on a 404
    public async Task<string?> ReadText(string path)
    {
        var response = await Call("GET", path, accept: "text/plain");
        return response.Status switch
        {
            200 => response.Text,
            404 => null,
            403 => throw new BitbucketForbiddenException(DescribeFailure(response.Status, path)),
            _ => throw new InvalidOperationException(DescribeFailure(response.Status, path)),
        };
    }


    // The values of every page
    public async Task<IReadOnlyList<JsonElement>> ReadAll(
        string path,
        IReadOnlyDictionary<string, string>? query = null)
    {
        var values = new List<JsonElement>();
        var page = await Read(path, query) ?? throw new InvalidOperationException($"Bitbucket does not know {path}");

        while (true)
        {
            if (page.TryGetProperty("values", out var pageValues))
                values.AddRange(pageValues.EnumerateArray());
            if (!page.TryGetProperty("next", out var next) || next.GetString() is not { } nextUrl)
                return values;
            if (await Read(nextUrl) is not { } nextPage)
                return values;

            page = nextPage;
        }
    }


    // The answer, or why Bitbucket refused the change
    public Task<(JsonElement Body, PullRequestRefusal? Refusal)> PostChange(string path, object body) =>
        Change("POST", path, body);


    public Task<(JsonElement Body, PullRequestRefusal? Refusal)> PutChange(string path, object body) =>
        Change("PUT", path, body);


    public Task<(JsonElement Body, PullRequestRefusal? Refusal)> DeleteChange(string path) => Change("DELETE", path);


    async Task<(JsonElement Body, PullRequestRefusal? Refusal)> Change(string method, string path, object? body = null)
    {
        var response = await Call(method, path, body: body);
        var answer = ParseOrNull(response.Text);
        if (response.Status is >= 200 and < 300)
            return (answer ?? JsonPayload.Parse("{}"), null);

        var message = answer is { ValueKind: JsonValueKind.Object } error
                      && error.TryGetProperty("error", out var details)
                      && details.ValueKind == JsonValueKind.Object
                      && details.TryGetProperty("message", out var text)
            ? text.ToString()
            : DescribeFailure(response.Status, path);

        return response.Status switch
        {
            404 => (default, PullRequestRefusal.Missing(message)),
            400 or 403 or 409 or 422 => (default, new PullRequestRefusal(message)),
            _ => throw new InvalidOperationException(DescribeFailure(response.Status, path)),
        };
    }


    async Task<HttpFetchResponse> Call(
        string method,
        string path,
        IReadOnlyDictionary<string, string>? query = null,
        string accept = "application/json",
        object? body = null)
    {
        var headers = new Dictionary<string, string>
        {
            ["Authorization"] = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{email}:{token}")),
            ["Accept"] = accept,
        };
        if (body is not null)
            headers["Content-Type"] = "application/json";

        var request = new HttpFetchRequest(
            method,
            UrlOf(path, query),
            headers,
            body is null ? null : Encoding.UTF8.GetBytes(JsonPayload.Of(body)));
        var result = await Send(request);

        return result.Response ?? throw new InvalidOperationException(
            $"Bitbucket could not be reached on {Unqueried(path)}: {result.Message}");
    }


    // The `next` link of a page is a whole URL
    static Uri UrlOf(string path, IReadOnlyDictionary<string, string>? query)
    {
        var url = path.StartsWith("http", StringComparison.Ordinal) ? path : BaseUrl + path;
        if (query is null || query.Count == 0)
            return new Uri(url);

        var parameters = string.Join(
            "&",
            query.Select(parameter =>
                $"{Uri.EscapeDataString(parameter.Key)}={Uri.EscapeDataString(parameter.Value)}"));
        return new Uri($"{url}{(url.Contains('?') ? '&' : '?')}{parameters}");
    }


    static JsonElement? ParseOrNull(string text)
    {
        try
        {
            return text.Trim() == "" ? null : JsonPayload.Parse(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }


    static string DescribeFailure(int status, string path) => $"Bitbucket answered {status} on {Unqueried(path)}";


    static string Unqueried(string path) => QueryString().Replace(path, "");


    [GeneratedRegex(@"\?.*")]
    private static partial Regex QueryString();
}
