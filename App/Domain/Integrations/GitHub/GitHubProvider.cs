using System.Text.Json;
using Cube.Env.Logging;
using Microsoft.Extensions.Logging;

namespace App.Domain.Integrations.GitHub;

// Pull requests are read through GraphQL, which alone gives their reviewers, their pipeline and the resolution of their
// threads in one call; comments, files and the diff through REST
public sealed class GitHubProvider(GitHubClient client) : IPullRequestProvider
{
    const int SearchPageLength = 50;

    // Every pull request of the account, wherever it is
    const string OpenPullRequestsSearch = "is:pr is:open author:@me archived:false";

    const string PullRequestFields = """
                                     fragment PullRequestFields on PullRequest {
                                       number title url state isDraft headRefName baseRefName headRefOid
                                       repository { nameWithOwner }
                                       author { login }
                                       comments { totalCount }
                                       reviews(first: 100) { nodes { body state } }
                                       reviewThreads(first: 100) { nodes { comments { totalCount } } }
                                       reviewRequests(first: 100) { nodes { requestedReviewer { ... on User { login } ... on Team { slug } } } }
                                       latestOpinionatedReviews(first: 100) { nodes { state author { login } } }
                                     }
                                     """;

    static readonly IReadOnlyDictionary<string, string> States = new Dictionary<string, string>
    {
        ["OPEN"] = PullRequestData.StateOpen,
        ["MERGED"] = PullRequestData.StateMerged,
        ["CLOSED"] = PullRequestData.StateDeclined,
    };

    static readonly IReadOnlyDictionary<string, string> Pipelines = new Dictionary<string, string>
    {
        ["SUCCESS"] = PullRequestData.PipelineSuccess,
        ["FAILURE"] = PullRequestData.PipelineFailed,
        ["ERROR"] = PullRequestData.PipelineFailed,
        ["PENDING"] = PullRequestData.PipelineRunning,
        ["EXPECTED"] = PullRequestData.PipelineRunning,
    };

    static readonly IReadOnlyDictionary<string, string> Reviews = new Dictionary<string, string>
    {
        ["APPROVED"] = PullRequestData.ReviewApproved,
        ["CHANGES_REQUESTED"] = PullRequestData.ReviewChangesRequested,
    };

    static readonly IReadOnlyDictionary<string, string> FileStatuses = new Dictionary<string, string>
    {
        ["added"] = PullRequestFile.StatusAdded,
        ["removed"] = PullRequestFile.StatusRemoved,
        ["renamed"] = PullRequestFile.StatusRenamed,
    };

    sealed record ReviewThread(string Id, string RootComment, bool Resolved);


    public async Task<IReadOnlyList<PullRequestData>> OpenPullRequests()
    {
        var pullRequests = new List<PullRequestData>();
        string? after = null;
        do
        {
            var data = await client.Query(
                """
                query OpenPullRequests($search: String!, $first: Int!, $after: String) {
                  search(query: $search, type: ISSUE, first: $first, after: $after) {
                    pageInfo { hasNextPage endCursor }
                    nodes { ...PullRequestFields }
                  }
                }
                """ + PullRequestFields,
                new
                {
                    search = OpenPullRequestsSearch,
                    first = SearchPageLength,
                    after,
                });

            pullRequests.AddRange(data.Items("search", "nodes").Select(ToData));
            after = data.Flag("search", "pageInfo", "hasNextPage")
                ? data.Text("search", "pageInfo", "endCursor")
                : null;
        } while (after is not null);

        return pullRequests;
    }


    public async Task<PullRequestData?> PullRequest(string repository, string externalId) =>
        await PullRequestNode(repository, externalId, "...PullRequestFields") is { } pullRequest
            ? ToData(pullRequest)
            : null;


    public async Task<PullRequestContent?> PullRequestContent(string repository, string externalId)
    {
        if (await PullRequestNode(repository, externalId, "...PullRequestFields body") is not { } pullRequest)
            return null;

        var threads = await Threads(repository, externalId) ?? [];
        var resolved = threads.Where(thread => thread.Resolved)
            .Select(thread => thread.RootComment)
            .ToHashSet();
        var path = $"/repos/{repository}";

        var comments = (await client.ReadAll($"{path}/issues/{externalId}/comments")).Select(ToGeneralComment)
            .Concat(
                (await client.ReadAll($"{path}/pulls/{externalId}/reviews")).Where(IsWritten).Select(ToReviewSummary))
            .Concat(
                (await client.ReadAll($"{path}/pulls/{externalId}/comments")).Select(comment =>
                    ToReviewComment(comment, resolved)))
            .OrderBy(comment => comment.Created, StringComparer.Ordinal)
            .ThenBy(comment => long.TryParse(comment.Id, out var id) ? id : 0);

        return new PullRequestContent(
            ToData(pullRequest),
            pullRequest.Text("body") ?? "",
            [.. comments],
            await Files(repository, externalId));
    }


    public async Task<IReadOnlyList<PullRequestData>?> SearchPullRequests(
        string repository,
        string? branch,
        string state,
        int limit)
    {
        if (!PullRequestData.States.Contains(state))
            throw new ArgumentException($"Unknown pull request state {state}", nameof(state));

        // GitHub never supersedes a pull request: the repository is still read, to tell an unknown one
        var githubState = States.FirstOrDefault(known => known.Value == state).Key;
        var (owner, name) = Split(repository);
        var data = await client.Query(
            """
            query SearchPullRequests($owner: String!, $name: String!, $first: Int!, $states: [PullRequestState!], $branch: String, $any: Boolean!) {
              repository(owner: $owner, name: $name) {
                pullRequests(first: $first, states: $states, headRefName: $branch, orderBy: { field: UPDATED_AT, direction: DESC }) @include(if: $any) {
                  nodes { ...PullRequestFields }
                }
              }
            }
            """ + PullRequestFields,
            new
            {
                owner,
                name,
                first = limit,
                states = githubState is null ? null : new[] { githubState },
                branch,
                any = githubState is not null,
            });

        if (data.At("repository") is not { } found)
            return null;

        return [.. found.Items("pullRequests", "nodes").Select(ToData)];
    }


    // GitHub gives the three-dot diff, from the merge base
    public Task<string?> PullRequestDiff(string repository, string externalId) =>
        client.ReadText($"/repos/{repository}/pulls/{externalId}", "application/vnd.github.diff");


    public async Task<PullRequestOutcome<PullRequestContent>> CreatePullRequest(
        string repository,
        string title,
        string sourceBranch,
        string? targetBranch,
        string description,
        bool draft)
    {
        if (targetBranch is null)
        {
            if (await client.Read($"/repos/{repository}") is not { } found)
                return PullRequestRefusal.Missing("Repository not found");
            targetBranch = found.Text("default_branch")!;
        }

        var (created, refusal) = await client.PostChange(
            $"/repos/{repository}/pulls",
            new
            {
                title,
                head = sourceBranch,
                @base = targetBranch,
                body = description,
                draft,
            });
        if (refusal is not null)
            return refusal;

        var number = created.Text("number")!;
        var data = await PullRequest(repository, number)
                   ?? throw new InvalidOperationException($"GitHub does not know {repository}#{number} it just opened");
        return new PullRequestContent(data, description, [], await Files(repository, number));
    }


    public async Task<PullRequestOutcome<PullRequestData>> MarkPullRequestReady(string repository, string externalId)
    {
        if (await PullRequestNode(repository, externalId, "id") is not { } pullRequest)
            return PullRequestRefusal.Missing();

        var (data, refusal) = await client.Mutate(
            """
            mutation MarkPullRequestReady($id: ID!) {
              markPullRequestReadyForReview(input: { pullRequestId: $id }) { pullRequest { ...PullRequestFields } }
            }
            """ + PullRequestFields,
            new { id = pullRequest.Text("id") });

        return refusal is null ? ToData(data.At("markPullRequestReadyForReview", "pullRequest")!.Value) : refusal;
    }


    public async Task<PullRequestOutcome<PullRequestContent>> UpdatePullRequestDescription(
        string repository,
        string externalId,
        string description)
    {
        var path = $"/repos/{repository}/pulls/{externalId}";
        if (await client.Read(path) is not { } current)
            return PullRequestRefusal.Missing();
        if (current.Text("user", "login") is not { } author || author != await client.Account())
            return PullRequestRefusal.NotOwn(current.Text("user", "login") ?? "someone else");

        var (_, refusal) = await client.PatchChange(path, new { body = description });
        return refusal ?? (PullRequestOutcome<PullRequestContent>)(await PullRequestContent(repository, externalId))!;
    }


    // A reply joins a review thread; a comment on a file opens one on the head commit; any other is a general comment
    public async Task<PullRequestOutcome<PullRequestComment>> CommentPullRequest(
        string repository,
        string externalId,
        string body,
        string? parent,
        string? path,
        long? line)
    {
        var pulls = $"/repos/{repository}/pulls/{externalId}";
        if (await client.Read(pulls) is not { } pullRequest)
            return PullRequestRefusal.Missing();

        if (parent is not null)
        {
            var (reply, replyRefusal) = await client.PostChange($"{pulls}/comments/{parent}/replies", new { body });
            return replyRefusal is null ? ToReviewComment(reply, new HashSet<string>()) : replyRefusal;
        }

        if (path is not null)
        {
            var commit = pullRequest.Text("head", "sha");
            object comment = line is null
                ? new
                {
                    body,
                    commit_id = commit,
                    path,
                    subject_type = "file",
                }
                : new
                {
                    body,
                    commit_id = commit,
                    path,
                    line,
                    side = "RIGHT",
                };
            var (posted, refusal) = await client.PostChange($"{pulls}/comments", comment);
            return refusal is null ? ToReviewComment(posted, new HashSet<string>()) : refusal;
        }

        var (general, generalRefusal) = await client.PostChange(
            $"/repos/{repository}/issues/{externalId}/comments",
            new { body });
        return generalRefusal is null ? ToGeneralComment(general) : generalRefusal;
    }


    public async Task<PullRequestRefusal?> ResolveThread(
        string repository,
        string externalId,
        string comment,
        bool resolved)
    {
        if (await Threads(repository, externalId) is not { } threads)
            return PullRequestRefusal.Missing();
        if (threads.FirstOrDefault(thread => thread.RootComment == comment) is not { } found)
            return PullRequestRefusal.Missing("Thread not found: give the first comment of a review thread");

        var mutation = resolved ? "resolveReviewThread" : "unresolveReviewThread";
        var (_, refusal) = await client.Mutate(
            $$"""
              mutation ResolveThread($id: ID!) {
                {{mutation}}(input: { threadId: $id }) { thread { isResolved } }
              }
              """,
            new { id = found.Id });

        return refusal;
    }


    public async Task<string> PipelineStatus(string repository, string externalId)
    {
        var pullRequest = await PullRequestNode(
            repository,
            externalId,
            "commits(last: 1) { nodes { commit { statusCheckRollup { state } } } }");
        var state = pullRequest?.Items("commits", "nodes")
            .FirstOrDefault()
            .Text("commit", "statusCheckRollup", "state");

        return state is null
            ? PullRequestData.PipelineNone
            : Pipelines.GetValueOrDefault(state, PullRequestData.PipelineNone);
    }


    // Null when the repository or the pull request does not exist
    async Task<JsonElement?> PullRequestNode(string repository, string externalId, string fields)
    {
        var (owner, name) = Split(repository);
        var data = await client.Query(
            $$"""
              query PullRequest($owner: String!, $name: String!, $number: Int!) {
                repository(owner: $owner, name: $name) { pullRequest(number: $number) { {{fields}} } }
              }
              """ + (fields.Contains("...PullRequestFields") ? PullRequestFields : ""),
            new
            {
                owner,
                name,
                number = long.Parse(externalId),
            });

        return data.At("repository", "pullRequest");
    }


    // Null when the repository or the pull request does not exist
    async Task<IReadOnlyList<ReviewThread>?> Threads(string repository, string externalId)
    {
        var (owner, name) = Split(repository);
        var threads = new List<ReviewThread>();
        string? after = null;
        do
        {
            var data = await client.Query(
                """
                query Threads($owner: String!, $name: String!, $number: Int!, $after: String) {
                  repository(owner: $owner, name: $name) {
                    pullRequest(number: $number) {
                      reviewThreads(first: 100, after: $after) {
                        pageInfo { hasNextPage endCursor }
                        nodes { id isResolved comments(first: 1) { nodes { databaseId } } }
                      }
                    }
                  }
                }
                """,
                new
                {
                    owner,
                    name,
                    number = long.Parse(externalId),
                    after,
                });
            if (data.At("repository", "pullRequest", "reviewThreads") is not { } page)
                return null;

            threads.AddRange(
                page.Items("nodes")
                    .Select(thread => new ReviewThread(
                        thread.Text("id") ?? "",
                        thread.Items("comments", "nodes")
                            .FirstOrDefault()
                            .Text("databaseId") ?? "",
                        thread.Flag("isResolved"))));
            after = page.Flag("pageInfo", "hasNextPage") ? page.Text("pageInfo", "endCursor") : null;
        } while (after is not null);

        return threads;
    }


    // Null when the token lacks the permission to read the repository
    async Task<IReadOnlyList<PullRequestFile>?> Files(string repository, string externalId)
    {
        try
        {
            return [.. (await client.ReadAll($"/repos/{repository}/pulls/{externalId}/files")).Select(ToFile)];
        }
        catch (GitHubForbiddenException exception)
        {
            Logger.Instance.LogWarning(
                "Cannot list the files of {Repository}#{PullRequest}: {Reason}",
                repository,
                externalId,
                exception.Message);
            return null;
        }
    }


    static PullRequestFile ToFile(JsonElement file)
    {
        var status = FileStatuses.GetValueOrDefault(file.Text("status") ?? "", PullRequestFile.StatusModified);

        return new PullRequestFile(
            file.Text("filename") ?? "",
            status == PullRequestFile.StatusRenamed ? file.Text("previous_filename") : null,
            status,
            file.Number("additions") ?? 0,
            file.Number("deletions") ?? 0);
    }


    // The body of a review shows as a comment on GitHub; a review left without one only carries inline comments
    static bool IsWritten(JsonElement review) =>
        review.Text("body") is { Length: > 0 } && review.Text("state") != "PENDING";


    static PullRequestComment ToGeneralComment(JsonElement comment) =>
        new(
            comment.Text("id") ?? "",
            null,
            comment.Text("user", "login") ?? "",
            comment.Text("created_at") ?? "",
            comment.Text("body") ?? "",
            null,
            null,
            false);


    static PullRequestComment ToReviewSummary(JsonElement review) =>
        new(
            review.Text("id") ?? "",
            null,
            review.Text("user", "login") ?? "",
            review.Text("submitted_at") ?? "",
            review.Text("body") ?? "",
            null,
            null,
            false);


    // `in_reply_to_id` is always the first comment of the thread, which carries its resolution
    static PullRequestComment ToReviewComment(JsonElement comment, IReadOnlySet<string> resolvedThreads)
    {
        var id = comment.Text("id") ?? "";
        var parent = comment.Text("in_reply_to_id");

        return new PullRequestComment(
            id,
            parent,
            comment.Text("user", "login") ?? "",
            comment.Text("created_at") ?? "",
            comment.Text("body") ?? "",
            comment.Text("path"),
            comment.Number("line") ?? comment.Number("original_line"),
            resolvedThreads.Contains(parent ?? id));
    }


    static PullRequestData ToData(JsonElement pullRequest)
    {
        var state = pullRequest.Text("state") ?? "";
        var reviewComments = pullRequest.Items("reviewThreads", "nodes")
            .Sum(thread => thread.Number("comments", "totalCount") ?? 0);
        var reviewBodies = pullRequest.Items("reviews", "nodes").Count(IsWritten);

        return new PullRequestData(
            pullRequest.Text("number") ?? "",
            pullRequest.Text("repository", "nameWithOwner") ?? "",
            pullRequest.Text("title") ?? "",
            pullRequest.Text("author", "login") ?? "",
            States.GetValueOrDefault(state) ?? state.ToLowerInvariant(),
            pullRequest.Flag("isDraft"),
            pullRequest.Text("headRefName") ?? "",
            pullRequest.Text("baseRefName") ?? "",
            pullRequest.Text("headRefOid") ?? "",
            pullRequest.Text("url") ?? "",
            (pullRequest.Number("comments", "totalCount") ?? 0) + reviewComments + reviewBodies,
            Reviewers(pullRequest));
    }


    // A pending request wins over an earlier review: the author asked for a new one. Teams are keyed apart from users
    static IReadOnlyDictionary<string, PullRequestReviewer> Reviewers(JsonElement pullRequest)
    {
        var reviewers = new Dictionary<string, PullRequestReviewer>();
        foreach (var review in pullRequest.Items("latestOpinionatedReviews", "nodes"))
        {
            if (review.Text("author", "login") is not { } login
                || !Reviews.TryGetValue(review.Text("state") ?? "", out var status))
                continue;
            reviewers[login] = new PullRequestReviewer(login, status);
        }

        foreach (var request in pullRequest.Items("reviewRequests", "nodes"))
        {
            if (request.Text("requestedReviewer", "login") is { } login)
                reviewers[login] = new PullRequestReviewer(login, PullRequestData.ReviewPending);
            else if (request.Text("requestedReviewer", "slug") is { } team)
                reviewers[$"team:{team}"] = new PullRequestReviewer(team, PullRequestData.ReviewPending);
        }

        return reviewers;
    }


    static (string Owner, string Name) Split(string repository)
    {
        var slash = repository.IndexOf('/');
        return (repository[..slash], repository[(slash + 1)..]);
    }
}
