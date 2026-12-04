using System.Text.RegularExpressions;
using App.Domain.Histories;
using App.Domain.Integrations.PullRequestChanges;
using App.Models;

namespace App.Domain.Integrations;

// Reads pull requests from their forge on demand: the stored state has neither their description, their comments nor
// their diff, and only holds the followed ones
public sealed partial class PullRequestService(
    IntegrationService integrations,
    IntegrationEvents integrationEvents,
    PullRequestSync sync,
    Commented commented,
    Ready ready)
{
    public Task<PullRequest?> Find(long workspace, long id) =>
        PullRequest.FindWhereAsync(new Dictionary<string, object?> { ["id"] = id, ["workspace"] = workspace });

    // Null when the forge does not know it anymore
    public async Task<PullRequestContent?> Content(PullRequest pullRequest) =>
        await Integration.FindAsync(pullRequest.Integration) is { } integration
            ? await integrations.ProviderFor(integration).PullRequestContent(pullRequest.Repository, pullRequest.ExternalId)
            : null;

    // `repository` is its slug in the forge workspace of the integration. Null without integration, or when the forge
    // does not know it
    public Task<PullRequestContent?> RepositoryContent(long workspace, string repository, string number) =>
        InRepository(workspace, repository, (provider, fullName, _) => provider.PullRequestContent(fullName, number), null);

    public Task<IReadOnlyList<PullRequestData>?> Search(long workspace, string repository, string? branch, string state, int limit) =>
        InRepository(workspace, repository, (provider, fullName, _) => provider.SearchPullRequests(fullName, branch, state, limit), null);

    // `path` keeps the files at this path, or under this directory
    public async Task<string?> Diff(long workspace, string repository, string number, string? path = null)
    {
        var diff = await InRepository(workspace, repository, (provider, fullName, _) => provider.PullRequestDiff(fullName, number), null);
        return diff is null || path is null ? diff : OnlyPath(diff, path);
    }

    // `targetBranch` null for the main branch of the repository
    public Task<PullRequestOutcome<PullRequestContent>> Create(long workspace, long user, string repository, string title, string sourceBranch, string? targetBranch, string description, bool draft) =>
        InRepository(workspace, repository, async (provider, fullName, integration) =>
        {
            var created = await provider.CreatePullRequest(fullName, title, sourceBranch, targetBranch, description, draft);
            if (created.Value is { } content)
                await sync.Follow(integration, content.PullRequest, user);

            return created;
        }, PullRequestRefusal.Missing("Repository not found"));

    public Task<PullRequestOutcome<PullRequestData>> MarkReady(long workspace, long user, string repository, string number) =>
        InRepository(workspace, repository, async (provider, fullName, _) =>
        {
            var marked = await provider.MarkPullRequestReady(fullName, number);
            if (marked.Value is { } current)
                await Record(workspace, user, current, ready, row => row.Draft = current.Draft);

            return marked;
        }, PullRequestRefusal.Missing());

    public Task<PullRequestOutcome<PullRequestComment>> Comment(long workspace, long user, string repository, string number, string body, string? parent, string? path, long? line) =>
        InRepository(workspace, repository, async (provider, fullName, _) =>
        {
            var posted = await provider.CommentPullRequest(fullName, number, body, parent, path, line);
            if (posted.Value is not null)
                await CountComment(provider, workspace, user, fullName, number);

            return posted;
        }, PullRequestRefusal.Missing());

    // `comment` is the first comment of the thread. Null once done
    public Task<PullRequestRefusal?> ResolveThread(long workspace, string repository, string number, string comment, bool resolved) =>
        InRepository(workspace, repository, (provider, fullName, _) => provider.ResolveThread(fullName, number, comment, resolved), PullRequestRefusal.Missing());

    public static object CommentPayload(PullRequestComment comment) => new
    {
        id = comment.Id,
        parent = comment.Parent,
        author = comment.Author,
        created = comment.Created,
        body = comment.Body,
        path = comment.Path,
        line = comment.Line,
        resolved = comment.Resolved,
    };

    // `unresolved` keeps only the comments of the threads still open
    public async Task<Dictionary<string, object?>> ContentPayload(long workspace, PullRequestContent content, bool unresolved = false)
    {
        var comments = unresolved ? content.Comments.Where(comment => !comment.Resolved) : content.Comments;
        var payload = SummaryPayload(content.PullRequest, await StoredIds(workspace, content.PullRequest.Repository));
        payload["description"] = content.Description;
        payload["files"] = content.Files?.Select(file => new
        {
            path = file.Path,
            previous_path = file.PreviousPath,
            status = file.Status,
            lines_added = file.LinesAdded,
            lines_removed = file.LinesRemoved,
        }).ToList();
        payload["comments"] = comments.Select(CommentPayload).ToList();

        return payload;
    }

    // Of one repository
    public async Task<List<Dictionary<string, object?>>> SearchPayload(long workspace, IReadOnlyList<PullRequestData> pullRequests)
    {
        if (pullRequests.Count == 0)
            return [];

        var stored = await StoredIds(workspace, pullRequests[0].Repository);
        return [.. pullRequests.Select(pullRequest =>
        {
            var payload = SummaryPayload(pullRequest, stored);
            payload["comment_count"] = pullRequest.CommentCount;
            payload["reviewers"] = pullRequest.Reviewers.Values.Select(reviewer => new { name = reviewer.Name, status = reviewer.Status }).ToList();
            return payload;
        })];
    }

    async Task CountComment(IPullRequestProvider provider, long workspace, long user, string fullName, string number)
    {
        if (await FindStored(workspace, fullName, number) is null)
            return;

        if (await provider.PullRequest(fullName, number) is { } current)
            await Record(workspace, user, current, commented, row => row.CommentCount = current.CommentCount);
    }

    // Only the field changed from Tower is stored: the next sync still announces what others changed meanwhile
    async Task Record(long workspace, long user, PullRequestData current, IPullRequestChangeDetector detector, Action<PullRequest> store)
    {
        if (await FindStored(workspace, current.Repository, current.ExternalId) is not { } row)
            return;

        var changes = detector.Detect(row.ToState(new Dictionary<string, PullRequestReviewer>()), new PullRequestState(current, row.PipelineStatus));
        store(row);
        await row.SaveAsync();

        var lines = new List<History>();
        foreach (var change in changes)
            lines.Add(await integrationEvents.LogPullRequest(row, change, HistoryService.OriginUser, user));
        await integrationEvents.Announce(lines);
    }

    static Task<PullRequest?> FindStored(long workspace, string fullName, string number) =>
        PullRequest.FindWhereAsync(new Dictionary<string, object?> { ["workspace"] = workspace, ["repository"] = fullName, ["external_id"] = number });

    // `id` is null when Tower does not follow it
    static Dictionary<string, object?> SummaryPayload(PullRequestData pullRequest, IReadOnlyDictionary<string, long> stored) => new()
    {
        ["id"] = stored.TryGetValue(pullRequest.ExternalId, out var id) ? id : null,
        ["number"] = pullRequest.ExternalId,
        ["repository"] = pullRequest.Repository,
        ["url"] = pullRequest.Url,
        ["title"] = pullRequest.Title,
        ["author"] = pullRequest.Author,
        ["state"] = pullRequest.State,
        ["draft"] = pullRequest.Draft,
        ["source_branch"] = pullRequest.SourceBranch,
        ["target_branch"] = pullRequest.TargetBranch,
    };

    // Stored ids by external id
    static async Task<IReadOnlyDictionary<string, long>> StoredIds(long workspace, string repository)
    {
        var rows = await PullRequest.Select()
            .Where("workspace", workspace)
            .Where("repository", repository)
            .FetchAsync();

        return rows.ToDictionary(row => row.ExternalId, row => row.Id);
    }

    // Always inside the forge workspace of the integration; `withoutIntegration` is the answer without one
    async Task<T> InRepository<T>(long workspace, string repository, Func<IPullRequestProvider, string, Integration, Task<T>> read, T withoutIntegration)
    {
        if (await integrations.FindBitbucket(workspace) is not { } integration)
            return withoutIntegration;

        return await read(integrations.ProviderFor(integration), $"{integration.Setting("workspace")}/{repository}", integration);
    }

    // Keeps the sections of a unified diff whose file, before or after, is at this path or under it
    static string OnlyPath(string diff, string path)
    {
        path = path.Trim('/');

        return string.Concat(DiffSection().Split(diff).Where(section =>
        {
            var files = DiffFiles().Match(section);
            return files.Success && new[] { files.Groups[1].Value, files.Groups[2].Value }.Any(file => file == path || file.StartsWith($"{path}/", StringComparison.Ordinal));
        }));
    }

    [GeneratedRegex(@"^(?=diff --git )", RegexOptions.Multiline)]
    private static partial Regex DiffSection();

    [GeneratedRegex(@"^diff --git a/(.+?) b/(.+?)$", RegexOptions.Multiline)]
    private static partial Regex DiffFiles();
}
