using System.Text;
using System.Text.Json;
using App.Helpers;
using Cube.Web.Http.Client;

namespace App.Domain.Integrations.GitHub;

// GitHub refused to read: the token lacks a permission for this resource
public sealed class GitHubForbiddenException(string message) : Exception(message);

public sealed class GitHubClient(string token) : HttpFetcher
{
    public const string BaseUrl = "https://api.github.com";

    public const int PageLength = 100;

    const string ApiVersion = "2022-11-28";

    // GitHub refuses a call without User-Agent
    public override string UserAgent => "tower";


    // The login of the account of the token, null when GitHub refuses the token
    public async Task<string?> Account()
    {
        var response = await Call("GET", "/user");
        return response.Status switch
        {
            200 => JsonPayload.Parse(response.Text).Text("login"),
            401 => null,
            _ => throw new InvalidOperationException(DescribeFailure(response, "/user")),
        };
    }


    // Null on a 404
    public async Task<JsonElement?> Read(string path, IReadOnlyDictionary<string, string>? query = null)
    {
        var response = await Call("GET", path, query);
        return response.Status switch
        {
            200 => JsonPayload.Parse(response.Text),
            404 => null,
            403 => throw new GitHubForbiddenException(DescribeFailure(response, path)),
            _ => throw new InvalidOperationException(DescribeFailure(response, path)),
        };
    }


    // The body of a text answer (a diff), null on a 404
    public async Task<string?> ReadText(string path, string accept)
    {
        var response = await Call("GET", path, accept: accept);
        return response.Status switch
        {
            200 => response.Text,
            404 => null,
            403 => throw new GitHubForbiddenException(DescribeFailure(response, path)),
            _ => throw new InvalidOperationException(DescribeFailure(response, path)),
        };
    }


    public async Task<IReadOnlyList<JsonElement>> ReadAll(string path)
    {
        var items = new List<JsonElement>();
        for (var page = 1;; page++)
        {
            var answer = await Read(
                             path,
                             new Dictionary<string, string>
                             {
                                 ["per_page"] = PageLength.ToString(),
                                 ["page"] = page.ToString(),
                             })
                         ?? throw new InvalidOperationException($"GitHub does not know {path}");
            var pageItems = answer.EnumerateArray().ToList();
            items.AddRange(pageItems);
            if (pageItems.Count < PageLength)
                return items;
        }
    }


    public Task<(JsonElement Body, PullRequestRefusal? Refusal)> PostChange(string path, object body) =>
        Change("POST", path, body);


    public Task<(JsonElement Body, PullRequestRefusal? Refusal)> PatchChange(string path, object body) =>
        Change("PATCH", path, body);


    async Task<(JsonElement Body, PullRequestRefusal? Refusal)> Change(string method, string path, object body)
    {
        var response = await Call(method, path, body: body);
        if (response.IsOk)
            return (JsonPayload.Parse(response.Text), null);

        var message = RefusalMessage(response) ?? DescribeFailure(response, path);
        return response.Status switch
        {
            404 => (default, PullRequestRefusal.Missing(message)),
            400 or 403 or 409 or 422 => (default, new PullRequestRefusal(message)),
            _ => throw new InvalidOperationException(DescribeFailure(response, path)),
        };
    }


    // The data of a GraphQL query, a missing object being null in it. Any other error is thrown
    public async Task<JsonElement> Query(string query, object variables)
    {
        var (data, errors) = await Graph(query, variables);
        if (errors.FirstOrDefault(error => error.Text("type") != "NOT_FOUND") is
            { ValueKind: JsonValueKind.Object } error)
            throw new InvalidOperationException($"GitHub refused the query: {error.Text("message")}");

        return data;
    }


    public async Task<(JsonElement Data, PullRequestRefusal? Refusal)> Mutate(string mutation, object variables)
    {
        var (data, errors) = await Graph(mutation, variables);
        if (errors.Count == 0)
            return (data, null);

        var message = string.Join(" ", errors.Select(error => error.Text("message")));
        return (data,
            errors.All(error => error.Text("type") == "NOT_FOUND")
                ? PullRequestRefusal.Missing(message)
                : new PullRequestRefusal(message));
    }


    async Task<(JsonElement Data, IReadOnlyList<JsonElement> Errors)> Graph(string query, object variables)
    {
        var response = await Call(
            "POST",
            "/graphql",
            body: new
            {
                query,
                variables,
            });
        if (!response.IsOk)
            throw new InvalidOperationException(DescribeFailure(response, "/graphql"));

        var answer = JsonPayload.Parse(response.Text);
        return (answer.At("data") ?? JsonPayload.Parse("{}"), [.. answer.Items("errors")]);
    }


    async Task<HttpFetchResponse> Call(
        string method,
        string path,
        IReadOnlyDictionary<string, string>? query = null,
        string accept = "application/vnd.github+json",
        object? body = null)
    {
        var headers = new Dictionary<string, string>
        {
            ["Authorization"] = $"Bearer {token}",
            ["Accept"] = accept,
            ["X-GitHub-Api-Version"] = ApiVersion,
        };
        if (body is not null)
            headers["Content-Type"] = "application/json";

        var request = new HttpFetchRequest(
            method,
            UrlOf(path, query),
            headers,
            body is null ? null : Encoding.UTF8.GetBytes(JsonPayload.Of(body)));
        var result = await Send(request);

        return result.Response
               ?? throw new InvalidOperationException($"GitHub could not be reached on {path}: {result.Message}");
    }


    static Uri UrlOf(string path, IReadOnlyDictionary<string, string>? query)
    {
        if (query is null || query.Count == 0)
            return new Uri(BaseUrl + path);

        var parameters = string.Join(
            "&",
            query.Select(parameter =>
                $"{Uri.EscapeDataString(parameter.Key)}={Uri.EscapeDataString(parameter.Value)}"));
        return new Uri($"{BaseUrl}{path}?{parameters}");
    }


    // GitHub gives a general message, and the field errors of a 422 apart
    static string? RefusalMessage(HttpFetchResponse response)
    {
        JsonElement answer;
        try
        {
            answer = JsonPayload.Parse(response.Text);
        }
        catch (JsonException)
        {
            return null;
        }

        var details = answer.Items("errors")
            .Select(error => error.ValueKind == JsonValueKind.String ? error.GetString() : error.Text("message"))
            .OfType<string>()
            .ToList();
        var message = answer.Text("message");

        return details.Count == 0 ? message : $"{message}: {string.Join(", ", details)}";
    }


    static string DescribeFailure(HttpFetchResponse response, string path) =>
        RefusalMessage(response) is { } message
            ? $"GitHub answered {response.Status} on {path}: {message}"
            : $"GitHub answered {response.Status} on {path}";
}
