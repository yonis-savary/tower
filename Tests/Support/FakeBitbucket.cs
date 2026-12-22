using App.Domain.Integrations;
using Cube.Web.Http;
using Cube.Web.Routing;

namespace Tests.Support;

// Bitbucket as the sync reads it, for MockHttp<BitbucketClient>: the open pull requests of the account, the final state
// of the closed ones, and their pipelines. Every pull request is in team/api
public sealed class FakeBitbucket
{
    public const string Api = "/2.0";
    public const string AccountUuid = "me-uuid";

    public List<PullRequestData> Open { get; set; } = [];

    public Dictionary<string, PullRequestData> Final { get; set; } = [];

    public string Pipeline { get; set; } = PullRequestData.PipelineSuccess;

    public int PipelineCalls { get; private set; }

    // Bitbucket refuses the token
    public bool Failing { get; set; }


    public static PullRequestData PullRequest(string id = "1") =>
        new(
            id,
            "team/api",
            $"PR {id}",
            "Alice",
            PullRequestData.StateOpen,
            false,
            $"feature-{id}",
            "main",
            "abc",
            $"https://bitbucket.org/team/api/pull-requests/{id}",
            0,
            new Dictionary<string, PullRequestReviewer>());


    // Its answers come after the routes given: they win
    public IEnumerable<Route> Routes(params IEnumerable<Route> before) =>
    [
        .. before,
        Route.Get(
            $"{Api}/user",
            () => Failing
                ? Response.Json(new { error = "Unauthorized" }, 401)
                : Response.Json(new { uuid = AccountUuid })),
        Route.Get(
            $"{Api}/workspaces/team/pullrequests/{AccountUuid}",
            () => Response.Json(new { values = Open.Select(Json).ToList() })),
        Route.Get(
            Api + "/repositories/team/api/pullrequests/{int:id}/statuses",
            (Request request, long id) =>
            {
                PipelineCalls++;
                return Response.Json(new { values = Statuses(Pipeline) });
            }),
        Route.Get(
            Api + "/repositories/team/api/pullrequests/{int:id}",
            (Request request, long id) =>
                Final.TryGetValue(id.ToString(), out var final) ? Response.Json(Json(final)) : Response.NotFound()),
    ];


    // A pull request as Bitbucket writes it
    public static Dictionary<string, object?> Json(PullRequestData pullRequest) =>
        new()
        {
            ["id"] = long.Parse(pullRequest.ExternalId),
            ["title"] = pullRequest.Title,
            ["state"] = pullRequest.State.ToUpperInvariant(),
            ["draft"] = pullRequest.Draft,
            ["comment_count"] = pullRequest.CommentCount,
            ["author"] = new { display_name = pullRequest.Author },
            ["source"] = new
            {
                branch = new { name = pullRequest.SourceBranch },
                commit = new { hash = pullRequest.SourceCommit },
            },
            ["destination"] = new
            {
                branch = new { name = pullRequest.TargetBranch },
                repository = new { full_name = pullRequest.Repository },
            },
            ["links"] = new { html = new { href = pullRequest.Url } },
            ["participants"] = pullRequest.Reviewers.Select(reviewer => new
                {
                    role = "REVIEWER",
                    approved = reviewer.Value.Status == PullRequestData.ReviewApproved,
                    state = reviewer.Value.Status == PullRequestData.ReviewPending ? null : reviewer.Value.Status,
                    user = new
                    {
                        account_id = reviewer.Key,
                        display_name = reviewer.Value.Name,
                    },
                })
                .ToList(),
        };


    static List<object> Statuses(string pipeline) =>
        pipeline switch
        {
            PullRequestData.PipelineSuccess => [new { state = "SUCCESSFUL" }],
            PullRequestData.PipelineFailed => [new { state = "SUCCESSFUL" }, new { state = "FAILED" }],
            PullRequestData.PipelineRunning => [new { state = "INPROGRESS" }],
            _ => [],
        };
}
