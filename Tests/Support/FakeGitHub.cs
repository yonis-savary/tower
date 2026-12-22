using System.Text.Json;
using System.Text.RegularExpressions;
using App.Domain.Integrations;
using Cube.Web.Http;
using Cube.Web.Routing;

namespace Tests.Support;

// GitHub as the sync reads it, for MockHttp<GitHubClient>: the account of the token, its open pull requests, the final
// state of the closed ones and their pipelines, through GraphQL. Every pull request is in acme/api
public sealed partial class FakeGitHub
{
    public const string Account = "me";
    public const string Token = "ghp_token";

    public List<PullRequestData> Open { get; set; } = [];

    public Dictionary<string, PullRequestData> Final { get; set; } = [];

    // GitHub's own rollup state, null for a commit without check
    public string? Pipeline { get; set; } = "SUCCESS";

    // The GraphQL calls by operation name, with their variables
    public List<(string Operation, JsonElement Variables)> Queries { get; } = [];


    public static PullRequestData PullRequest(string id = "1") =>
        new(
            id,
            "acme/api",
            $"PR {id}",
            Account,
            PullRequestData.StateOpen,
            false,
            $"feature-{id}",
            "main",
            "abc",
            $"https://github.com/acme/api/pull/{id}",
            0,
            new Dictionary<string, PullRequestReviewer>());


    // Its answers come after the routes given: they win. `graph` answers an operation first, null to let this one answer
    public IEnumerable<Route> Routes(
        Func<string, JsonElement, object?>? graph = null,
        params IEnumerable<Route> before) =>
    [
        .. before,
        Route.Get(
            "/user",
            (Request request) => request.GetHeader("Authorization") == $"Bearer {Token}"
                ? Response.Json(new { login = Account })
                : Response.Json(new { message = "Bad credentials" }, 401)),
        Route.Post(
            "/graphql",
            (Request request) =>
            {
                var call = JsonDocument.Parse(request.Body).RootElement.Clone();
                var operation = OperationName().Match(call.GetProperty("query").GetString()!).Groups[1].Value;
                var variables = call.GetProperty("variables");
                Queries.Add((operation, variables));

                return Response.Json(
                    new { data = graph?.Invoke(operation, variables) ?? Answer(operation, variables) });
            }),
    ];


    object? Answer(string operation, JsonElement variables) =>
        operation switch
        {
            "OpenPullRequests" => new
            {
                search = new
                {
                    pageInfo = new { hasNextPage = false },
                    nodes = Open.Select(Node).ToList(),
                },
            },
            "PullRequest" => new
            {
                repository = new
                {
                    pullRequest = Find(
                        variables.GetProperty("number")
                            .GetInt64()
                            .ToString()),
                },
            },
            _ => null,
        };


    object? Find(string number)
    {
        if (Open.FirstOrDefault(pullRequest => pullRequest.ExternalId == number) is { } open)
            return WithPipeline(Node(open));

        return Final.TryGetValue(number, out var final) ? WithPipeline(Node(final)) : null;
    }


    Dictionary<string, object?> WithPipeline(Dictionary<string, object?> node)
    {
        node["commits"] = new
        {
            nodes = new[]
            {
                new { commit = new { statusCheckRollup = Pipeline is null ? null : new { state = Pipeline } } },
            },
        };
        return node;
    }


    // A pull request as GitHub's GraphQL writes it
    public static Dictionary<string, object?> Node(PullRequestData pullRequest) =>
        new()
        {
            ["id"] = $"PR_{pullRequest.ExternalId}",
            ["number"] = long.Parse(pullRequest.ExternalId),
            ["title"] = pullRequest.Title,
            ["url"] = pullRequest.Url,
            ["state"] = pullRequest.State switch
            {
                PullRequestData.StateMerged => "MERGED",
                PullRequestData.StateDeclined => "CLOSED",
                _ => "OPEN",
            },
            ["isDraft"] = pullRequest.Draft,
            ["headRefName"] = pullRequest.SourceBranch,
            ["baseRefName"] = pullRequest.TargetBranch,
            ["headRefOid"] = pullRequest.SourceCommit,
            ["repository"] = new { nameWithOwner = pullRequest.Repository },
            ["author"] = new { login = pullRequest.Author },
            ["comments"] = new { totalCount = pullRequest.CommentCount },
            ["reviews"] = new { nodes = Array.Empty<object>() },
            ["reviewThreads"] = new { nodes = Array.Empty<object>() },
            ["reviewRequests"] = new
            {
                nodes = pullRequest.Reviewers
                    .Where(reviewer => reviewer.Value.Status == PullRequestData.ReviewPending)
                    .Select(reviewer => new { requestedReviewer = new { login = reviewer.Key } })
                    .ToList(),
            },
            ["latestOpinionatedReviews"] = new
            {
                nodes = pullRequest.Reviewers
                    .Where(reviewer => reviewer.Value.Status != PullRequestData.ReviewPending)
                    .Select(reviewer => new
                    {
                        state = reviewer.Value.Status.ToUpperInvariant(),
                        author = new { login = reviewer.Key },
                    })
                    .ToList(),
            },
        };


    [GeneratedRegex(@"^\s*(?:query|mutation)\s+(\w+)")]
    private static partial Regex OperationName();
}
