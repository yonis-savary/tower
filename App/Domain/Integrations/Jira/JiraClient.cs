using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using App.Helpers;
using Cube.Web.Http.Client;

namespace App.Domain.Integrations.Jira;

// `site` is https://<name>.atlassian.net
public sealed partial class JiraClient(string site, string email, string token) : HttpFetcher
{
    public string Site { get; } = site;

    public override string UserAgent => "tower";


    // Null on a 404
    public async Task<JsonElement?> Read(string path, IReadOnlyDictionary<string, string>? query = null)
    {
        var response = await Call("GET", path, query);
        return response.Status switch
        {
            200 => JsonPayload.Parse(response.Text),
            404 => null,
            _ => throw new InvalidOperationException(DescribeFailure(response.Status, path)),
        };
    }


    public async Task<byte[]> ReadBytes(string path)
    {
        var response = await Call("GET", path, accept: "*/*");
        return response.Status == 200
            ? response.Body
            : throw new InvalidOperationException(DescribeFailure(response.Status, path));
    }


    // The status and the answer, whatever they are
    public async Task<(int Status, JsonElement? Body)> Post(string path, object body)
    {
        var response = await Call("POST", path, body: body);
        try
        {
            return (response.Status, response.Text.Trim() == "" ? null : JsonPayload.Parse(response.Text));
        }
        catch (JsonException)
        {
            return (response.Status, null);
        }
    }


    public static string DescribeFailure(int status, string path) =>
        $"Jira answered {status} on {QueryString().Replace(path, "")}";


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

        var url = Site + path;
        if (query is { Count: > 0 })
            url += "?" + string.Join(
                "&",
                query.Select(parameter =>
                    $"{Uri.EscapeDataString(parameter.Key)}={Uri.EscapeDataString(parameter.Value)}"));

        var result = await Send(
            new HttpFetchRequest(
                method,
                new Uri(url),
                headers,
                body is null ? null : Encoding.UTF8.GetBytes(JsonPayload.Of(body))));
        return result.Response
               ?? throw new InvalidOperationException($"Jira could not be reached on {path}: {result.Message}");
    }


    [GeneratedRegex(@"\?.*")]
    private static partial Regex QueryString();
}
