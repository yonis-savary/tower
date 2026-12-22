using System.Text.Json;
using Cube.Env.Logging;
using Microsoft.Extensions.Logging;

namespace App.Domain.Integrations.Bitbucket;

public sealed class BitbucketProvider(BitbucketClient client, string workspace) : IPullRequestProvider
{
    const int PageLength = 50;

    // The largest page the comments and diffstat endpoints give
    const int CommentsPageLength = 100;
    const int FilesPageLength = 500;

    // Lists leave the participants out unless asked
    const string ListFields = "+values.participants";

    static readonly IReadOnlyDictionary<string, string> States = new Dictionary<string, string>
    {
        ["OPEN"] = PullRequestData.StateOpen,
        ["MERGED"] = PullRequestData.StateMerged,
        ["DECLINED"] = PullRequestData.StateDeclined,
        ["SUPERSEDED"] = PullRequestData.StateSuperseded,
    };


    public async Task<IReadOnlyList<PullRequestData>> OpenPullRequests()
    {
        var user = await AccountUuid();

        // The uuid comes with curly braces
        var values = await client.ReadAll(
            $"/workspaces/{workspace}/pullrequests/{Uri.EscapeDataString(user)}",
            new Dictionary<string, string>
            {
                ["state"] = "OPEN",
                ["pagelen"] = PageLength.ToString(),
                ["fields"] = ListFields,
            });

        return [.. values.Select(ToData)];
    }


    public async Task<PullRequestData?> PullRequest(string repository, string externalId) =>
        await client.Read($"/repositories/{repository}/pullrequests/{externalId}") is { } pullRequest
            ? ToData(pullRequest)
            : null;


    public async Task<PullRequestContent?> PullRequestContent(string repository, string externalId)
    {
        if (await client.Read($"/repositories/{repository}/pullrequests/{externalId}") is not { } pullRequest)
            return null;

        var comments = await client.ReadAll(
            $"/repositories/{repository}/pullrequests/{externalId}/comments",
            new Dictionary<string, string> { ["pagelen"] = CommentsPageLength.ToString() });

        return new PullRequestContent(
            ToData(pullRequest),
            DescriptionOf(pullRequest),
            Comments(comments),
            await Files(repository, externalId));
    }


    public async Task<IReadOnlyList<PullRequestData>?> SearchPullRequests(
        string repository,
        string? branch,
        string state,
        int limit)
    {
        var parameters = new Dictionary<string, string>
        {
            ["state"] = States.FirstOrDefault(known => known.Value == state).Key ?? throw new ArgumentException(
                $"Unknown pull request state {state}",
                nameof(state)),
            ["sort"] = "-updated_on",
            ["pagelen"] = limit.ToString(),
            ["fields"] = ListFields,
        };
        if (branch is not null)
            parameters["q"] = $"source.branch.name = \"{branch.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";

        if (await client.Read($"/repositories/{repository}/pullrequests", parameters) is not { } page)
            return null;

        return page.TryGetProperty("values", out var values) ? [.. values.EnumerateArray().Select(ToData)] : [];
    }


    // Bitbucket redirects to the diff of the two commits, from their merge base
    public Task<string?> PullRequestDiff(string repository, string externalId) =>
        client.ReadText($"/repositories/{repository}/pullrequests/{externalId}/diff");


    public async Task<PullRequestOutcome<PullRequestContent>> CreatePullRequest(
        string repository,
        string title,
        string sourceBranch,
        string? targetBranch,
        string description,
        bool draft)
    {
        var pullRequest = new Dictionary<string, object?>
        {
            ["title"] = title,
            ["description"] = description,
            ["source"] = new { branch = new { name = sourceBranch } },
            ["draft"] = draft,
        };
        if (targetBranch is not null)
            pullRequest["destination"] = new { branch = new { name = targetBranch } };

        var (created, refusal) = await client.PostChange($"/repositories/{repository}/pullrequests", pullRequest);
        if (refusal is not null)
            return refusal;

        var data = ToData(created);
        return new PullRequestContent(data, DescriptionOf(created), [], await Files(repository, data.ExternalId));
    }


    public async Task<PullRequestOutcome<PullRequestData>> MarkPullRequestReady(string repository, string externalId)
    {
        var path = $"/repositories/{repository}/pullrequests/{externalId}";
        if (await client.Read(path) is not { } current)
            return PullRequestRefusal.Missing();

        // Bitbucket asks for the title on every update of a pull request
        var (updated, refusal) = await client.PutChange(
            path,
            new
            {
                title = current.Text("title"),
                draft = false,
            });
        return refusal is null ? ToData(updated) : refusal;
    }


    public async Task<PullRequestOutcome<PullRequestContent>> UpdatePullRequestDescription(
        string repository,
        string externalId,
        string description)
    {
        var path = $"/repositories/{repository}/pullrequests/{externalId}";
        if (await client.Read(path) is not { } current)
            return PullRequestRefusal.Missing();
        if (current.Text("author", "uuid") != await AccountUuid())
            return PullRequestRefusal.NotOwn(current.Text("author", "display_name") ?? "someone else");

        // Bitbucket asks for the title on every update of a pull request
        var (_, refusal) = await client.PutChange(
            path,
            new
            {
                title = current.Text("title"),
                description,
            });
        return refusal ?? (PullRequestOutcome<PullRequestContent>)(await PullRequestContent(repository, externalId))!;
    }


    async Task<string> AccountUuid() =>
        (await client.Read("/user")) is { } account && account.Text("uuid") is { } uuid
            ? uuid
            : throw new InvalidOperationException("Bitbucket does not know the account of this token");


    public async Task<PullRequestOutcome<PullRequestComment>> CommentPullRequest(
        string repository,
        string externalId,
        string body,
        string? parent,
        string? path,
        long? line)
    {
        var comment = new Dictionary<string, object?> { ["content"] = new { raw = body } };
        if (parent is not null)
            comment["parent"] = new { id = long.Parse(parent) };
        if (path is not null)
            comment["inline"] = line is null
                ? new Dictionary<string, object?> { ["path"] = path }
                : new Dictionary<string, object?>
                {
                    ["path"] = path,
                    ["to"] = line,
                };

        var (posted, refusal) = await client.PostChange(
            $"/repositories/{repository}/pullrequests/{externalId}/comments",
            comment);
        return refusal is null ? ToComment(posted, posted.Has("resolution")) : refusal;
    }


    public async Task<PullRequestRefusal?> ResolveThread(
        string repository,
        string externalId,
        string comment,
        bool resolved)
    {
        var path = $"/repositories/{repository}/pullrequests/{externalId}/comments/{comment}/resolve";
        var (_, refusal) = resolved ? await client.PostChange(path, new { }) : await client.DeleteChange(path);
        return refusal;
    }


    public async Task<string> PipelineStatus(string repository, string externalId)
    {
        var statuses = (await client.ReadAll(
                $"/repositories/{repository}/pullrequests/{externalId}/statuses",
                new Dictionary<string, string> { ["pagelen"] = "100" }))
            .Select(status => status.Text("state"))
            .ToList();

        if (statuses.Count == 0)
            return PullRequestData.PipelineNone;
        if (statuses.Contains("FAILED") || statuses.Contains("STOPPED"))
            return PullRequestData.PipelineFailed;

        return statuses.Contains("INPROGRESS") ? PullRequestData.PipelineRunning : PullRequestData.PipelineSuccess;
    }


    // Null when the token lacks the scope to read the repository
    async Task<IReadOnlyList<PullRequestFile>?> Files(string repository, string externalId)
    {
        try
        {
            var files = await client.ReadAll(
                $"/repositories/{repository}/pullrequests/{externalId}/diffstat",
                new Dictionary<string, string> { ["pagelen"] = FilesPageLength.ToString() });
            return [.. files.Select(ToFile)];
        }
        catch (BitbucketForbiddenException exception)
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
        var old = file.Text("old", "path");
        var current = file.Text("new", "path");
        var status = file.Text("status") switch
        {
            "added" => PullRequestFile.StatusAdded,
            "removed" => PullRequestFile.StatusRemoved,
            "renamed" => PullRequestFile.StatusRenamed,
            _ => PullRequestFile.StatusModified,
        };

        return new PullRequestFile(
            current ?? old ?? "",
            status == PullRequestFile.StatusRenamed ? old : null,
            status,
            file.Number("lines_added") ?? 0,
            file.Number("lines_removed") ?? 0);
    }


    // Oldest first, without the deleted ones and the drafts
    static IReadOnlyList<PullRequestComment> Comments(IReadOnlyList<JsonElement> comments)
    {
        var byId = new Dictionary<string, JsonElement>();
        foreach (var comment in comments)
            byId[comment.Text("id") ?? ""] = comment;

        return
        [
            .. comments
                .Where(comment => !comment.Flag("deleted") && !comment.Flag("pending"))
                .Select(comment => ToComment(comment, ThreadRoot(comment, byId).Has("resolution")))
                .OrderBy(comment => comment.Created, StringComparer.Ordinal)
                .ThenBy(comment => long.TryParse(comment.Id, out var id) ? id : 0)
        ];
    }


    static PullRequestComment ToComment(JsonElement comment, bool resolved) =>
        new(
            comment.Text("id") ?? "",
            comment.Text("parent", "id"),
            comment.Text("user", "display_name") ?? "",
            comment.Text("created_on") ?? "",
            comment.Text("content", "raw") ?? "",
            comment.Text("inline", "path"),
            comment.Number("inline", "to") ?? comment.Number("inline", "from"),
            resolved);


    // Bitbucket marks the resolution on the first comment of a thread only
    static JsonElement ThreadRoot(JsonElement comment, IReadOnlyDictionary<string, JsonElement> byId)
    {
        var seen = new HashSet<string>();
        while (comment.Text("parent", "id") is { } parent && byId.TryGetValue(parent, out var parentComment)
                                                          && seen.Add(parent))
            comment = parentComment;

        return comment;
    }


    static string DescriptionOf(JsonElement pullRequest) =>
        pullRequest.Text("summary", "raw") ?? pullRequest.Text("description") ?? "";


    static PullRequestData ToData(JsonElement pullRequest)
    {
        var state = pullRequest.Text("state") ?? "";

        return new PullRequestData(
            pullRequest.Text("id") ?? "",
            pullRequest.Text("destination", "repository", "full_name") ?? "",
            pullRequest.Text("title") ?? "",
            pullRequest.Text("author", "display_name") ?? "",
            States.GetValueOrDefault(state) ?? state.ToLowerInvariant(),
            pullRequest.Flag("draft"),
            pullRequest.Text("source", "branch", "name") ?? "",
            pullRequest.Text("destination", "branch", "name") ?? "",
            pullRequest.Text("source", "commit", "hash") ?? "",
            pullRequest.Text("links", "html", "href") ?? "",
            pullRequest.Number("comment_count") ?? 0,
            Reviewers(pullRequest));
    }


    static IReadOnlyDictionary<string, PullRequestReviewer> Reviewers(JsonElement pullRequest)
    {
        var reviewers = new Dictionary<string, PullRequestReviewer>();
        if (pullRequest.At("participants") is not { ValueKind: JsonValueKind.Array } participants)
            return reviewers;

        foreach (var participant in participants.EnumerateArray())
        {
            var status = participant.Text("state") == "changes_requested"
                ? PullRequestData.ReviewChangesRequested
                : participant.Flag("approved")
                    ? PullRequestData.ReviewApproved
                    : PullRequestData.ReviewPending;
            if (participant.Text("role") != "REVIEWER" && status == PullRequestData.ReviewPending)
                continue;

            var id = participant.Text("user", "account_id") ?? participant.Text("user", "uuid") ?? "";
            if (id != "")
                reviewers[id] = new PullRequestReviewer(participant.Text("user", "display_name") ?? "", status);
        }

        return reviewers;
    }
}
