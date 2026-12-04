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
        var user = (await client.Read("/user")) is { } account && Text(account, "uuid") is { } uuid
            ? uuid
            : throw new InvalidOperationException("Bitbucket does not know the account of this token");

        // The uuid comes with curly braces
        var values = await client.ReadAll($"/workspaces/{workspace}/pullrequests/{Uri.EscapeDataString(user)}", new Dictionary<string, string>
        {
            ["state"] = "OPEN",
            ["pagelen"] = PageLength.ToString(),
            ["fields"] = ListFields,
        });

        return [.. values.Select(ToData)];
    }

    public async Task<PullRequestData?> PullRequest(string repository, string externalId) =>
        await client.Read($"/repositories/{repository}/pullrequests/{externalId}") is { } pullRequest ? ToData(pullRequest) : null;

    public async Task<PullRequestContent?> PullRequestContent(string repository, string externalId)
    {
        if (await client.Read($"/repositories/{repository}/pullrequests/{externalId}") is not { } pullRequest)
            return null;

        var comments = await client.ReadAll(
            $"/repositories/{repository}/pullrequests/{externalId}/comments",
            new Dictionary<string, string> { ["pagelen"] = CommentsPageLength.ToString() });

        return new PullRequestContent(ToData(pullRequest), DescriptionOf(pullRequest), Comments(comments), await Files(repository, externalId));
    }

    public async Task<IReadOnlyList<PullRequestData>?> SearchPullRequests(string repository, string? branch, string state, int limit)
    {
        var parameters = new Dictionary<string, string>
        {
            ["state"] = States.FirstOrDefault(known => known.Value == state).Key ?? throw new ArgumentException($"Unknown pull request state {state}", nameof(state)),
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

    public async Task<PullRequestOutcome<PullRequestContent>> CreatePullRequest(string repository, string title, string sourceBranch, string? targetBranch, string description, bool draft)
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
        var (updated, refusal) = await client.PutChange(path, new { title = Text(current, "title"), draft = false });
        return refusal is null ? ToData(updated) : refusal;
    }

    public async Task<PullRequestOutcome<PullRequestComment>> CommentPullRequest(string repository, string externalId, string body, string? parent, string? path, long? line)
    {
        var comment = new Dictionary<string, object?> { ["content"] = new { raw = body } };
        if (parent is not null)
            comment["parent"] = new { id = long.Parse(parent) };
        if (path is not null)
            comment["inline"] = line is null ? new Dictionary<string, object?> { ["path"] = path } : new Dictionary<string, object?> { ["path"] = path, ["to"] = line };

        var (posted, refusal) = await client.PostChange($"/repositories/{repository}/pullrequests/{externalId}/comments", comment);
        return refusal is null ? ToComment(posted, Has(posted, "resolution")) : refusal;
    }

    public async Task<PullRequestRefusal?> ResolveThread(string repository, string externalId, string comment, bool resolved)
    {
        var path = $"/repositories/{repository}/pullrequests/{externalId}/comments/{comment}/resolve";
        var (_, refusal) = resolved ? await client.PostChange(path, new { }) : await client.DeleteChange(path);
        return refusal;
    }

    public async Task<string> PipelineStatus(string repository, string externalId)
    {
        var statuses = (await client.ReadAll($"/repositories/{repository}/pullrequests/{externalId}/statuses", new Dictionary<string, string> { ["pagelen"] = "100" }))
            .Select(status => Text(status, "state"))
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
            Logger.Instance.LogWarning("Cannot list the files of {Repository}#{PullRequest}: {Reason}", repository, externalId, exception.Message);
            return null;
        }
    }

    static PullRequestFile ToFile(JsonElement file)
    {
        var old = Text(file, "old", "path");
        var current = Text(file, "new", "path");
        var status = Text(file, "status") switch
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
            Number(file, "lines_added") ?? 0,
            Number(file, "lines_removed") ?? 0);
    }

    // Oldest first, without the deleted ones and the drafts
    static IReadOnlyList<PullRequestComment> Comments(IReadOnlyList<JsonElement> comments)
    {
        var byId = new Dictionary<string, JsonElement>();
        foreach (var comment in comments)
            byId[Text(comment, "id") ?? ""] = comment;

        return [.. comments
            .Where(comment => !Flag(comment, "deleted") && !Flag(comment, "pending"))
            .Select(comment => ToComment(comment, Has(ThreadRoot(comment, byId), "resolution")))
            .OrderBy(comment => comment.Created, StringComparer.Ordinal)
            .ThenBy(comment => long.TryParse(comment.Id, out var id) ? id : 0)];
    }

    static PullRequestComment ToComment(JsonElement comment, bool resolved) => new(
        Text(comment, "id") ?? "",
        Text(comment, "parent", "id"),
        Text(comment, "user", "display_name") ?? "",
        Text(comment, "created_on") ?? "",
        Text(comment, "content", "raw") ?? "",
        Text(comment, "inline", "path"),
        Number(comment, "inline", "to") ?? Number(comment, "inline", "from"),
        resolved);

    // Bitbucket marks the resolution on the first comment of a thread only
    static JsonElement ThreadRoot(JsonElement comment, IReadOnlyDictionary<string, JsonElement> byId)
    {
        var seen = new HashSet<string>();
        while (Text(comment, "parent", "id") is { } parent && byId.TryGetValue(parent, out var parentComment) && seen.Add(parent))
            comment = parentComment;

        return comment;
    }

    static string DescriptionOf(JsonElement pullRequest) => Text(pullRequest, "summary", "raw") ?? Text(pullRequest, "description") ?? "";

    static PullRequestData ToData(JsonElement pullRequest)
    {
        var state = Text(pullRequest, "state") ?? "";

        return new PullRequestData(
            Text(pullRequest, "id") ?? "",
            Text(pullRequest, "destination", "repository", "full_name") ?? "",
            Text(pullRequest, "title") ?? "",
            Text(pullRequest, "author", "display_name") ?? "",
            States.GetValueOrDefault(state) ?? state.ToLowerInvariant(),
            Flag(pullRequest, "draft"),
            Text(pullRequest, "source", "branch", "name") ?? "",
            Text(pullRequest, "destination", "branch", "name") ?? "",
            Text(pullRequest, "source", "commit", "hash") ?? "",
            Text(pullRequest, "links", "html", "href") ?? "",
            Number(pullRequest, "comment_count") ?? 0,
            Reviewers(pullRequest));
    }

    static IReadOnlyDictionary<string, PullRequestReviewer> Reviewers(JsonElement pullRequest)
    {
        var reviewers = new Dictionary<string, PullRequestReviewer>();
        if (At(pullRequest, "participants") is not { ValueKind: JsonValueKind.Array } participants)
            return reviewers;

        foreach (var participant in participants.EnumerateArray())
        {
            var status = Text(participant, "state") == "changes_requested"
                ? PullRequestData.ReviewChangesRequested
                : Flag(participant, "approved") ? PullRequestData.ReviewApproved : PullRequestData.ReviewPending;
            if (Text(participant, "role") != "REVIEWER" && status == PullRequestData.ReviewPending)
                continue;

            var id = Text(participant, "user", "account_id") ?? Text(participant, "user", "uuid") ?? "";
            if (id != "")
                reviewers[id] = new PullRequestReviewer(Text(participant, "user", "display_name") ?? "", status);
        }

        return reviewers;
    }

    static JsonElement? At(JsonElement element, params string[] path)
    {
        foreach (var key in path)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(key, out element))
                return null;
        }

        return element.ValueKind == JsonValueKind.Null ? null : element;
    }

    // A number or a string, as text: the ids of Bitbucket are numbers
    static string? Text(JsonElement element, params string[] path) => At(element, path) switch
    {
        { ValueKind: JsonValueKind.String } text => text.GetString(),
        { ValueKind: JsonValueKind.Number } number => number.GetRawText(),
        _ => null,
    };

    static long? Number(JsonElement element, params string[] path) =>
        At(element, path) is { ValueKind: JsonValueKind.Number } number && number.TryGetInt64(out var value) ? value : null;

    static bool Flag(JsonElement element, string key) => At(element, key) is { ValueKind: JsonValueKind.True };

    static bool Has(JsonElement element, string key) => At(element, key) is not null;
}
