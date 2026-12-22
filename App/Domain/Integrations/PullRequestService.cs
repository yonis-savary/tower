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
        PullRequest.FindWhereAsync(
            new Dictionary<string, object?>
            {
                ["id"] = id,
                ["workspace"] = workspace,
            });


    // Null when the forge does not know it anymore
    public async Task<PullRequestContent?> Content(PullRequest pullRequest) =>
        await Integration.FindAsync(pullRequest.Integration) is { } integration
            ? await integrations.ProviderFor(integration)
                .PullRequestContent(pullRequest.Repository, pullRequest.ExternalId)
            : null;


    public async Task<PullRequestOutcome<Integration>> Forge(long workspace, string? source)
    {
        var forges = await integrations.Forges(workspace);
        if (source is not null)
            return forges.FirstOrDefault(forge => forge.Type == source) is { } named
                ? named
                : PullRequestRefusal.Missing($"No {source} integration in this workspace");

        return forges.Count switch
        {
            0 => PullRequestRefusal.Missing(
                "No forge integration in this workspace: set up Bitbucket or GitHub in the settings"),
            1 => forges[0],
            _ => new PullRequestRefusal(
                $"This workspace has several forges: give source, one of {string.Join(", ", forges.Select(forge => forge.Type))}"),
        };
    }


    // `repository` is its slug in the account of the forge. Null when the forge does not know it
    public Task<PullRequestContent?> RepositoryContent(Integration forge, string repository, string number) =>
        integrations.ProviderFor(forge).PullRequestContent(IntegrationService.RepositoryOf(forge, repository), number);


    public Task<IReadOnlyList<PullRequestData>?> Search(
        Integration forge,
        string repository,
        string? branch,
        string state,
        int limit) =>
        integrations.ProviderFor(forge)
            .SearchPullRequests(IntegrationService.RepositoryOf(forge, repository), branch, state, limit);


    // `path` keeps the files at this path, or under this directory
    public async Task<string?> Diff(Integration forge, string repository, string number, string? path = null)
    {
        var diff = await integrations.ProviderFor(forge)
            .PullRequestDiff(IntegrationService.RepositoryOf(forge, repository), number);
        return diff is null || path is null ? diff : OnlyPath(diff, path);
    }


    // `targetBranch` null for the main branch of the repository
    public async Task<PullRequestOutcome<PullRequestContent>> Create(
        Integration forge,
        long user,
        string repository,
        string title,
        string sourceBranch,
        string? targetBranch,
        string description,
        bool draft)
    {
        var created = await integrations.ProviderFor(forge)
            .CreatePullRequest(
                IntegrationService.RepositoryOf(forge, repository),
                title,
                sourceBranch,
                targetBranch,
                description,
                draft);
        if (created.Value is { } content)
            await sync.Follow(forge, content.PullRequest, user);

        return created;
    }


    public async Task<PullRequestOutcome<PullRequestData>> MarkReady(
        Integration forge,
        long user,
        string repository,
        string number)
    {
        var marked = await integrations.ProviderFor(forge)
            .MarkPullRequestReady(IntegrationService.RepositoryOf(forge, repository), number);
        if (marked.Value is { } current)
            await Record(forge, user, current, ready, row => row.Draft = current.Draft);

        return marked;
    }


    public Task<PullRequestOutcome<PullRequestContent>> UpdateDescription(
        Integration forge,
        string repository,
        string number,
        string description) =>
        integrations.ProviderFor(forge)
            .UpdatePullRequestDescription(IntegrationService.RepositoryOf(forge, repository), number, description);


    public async Task<PullRequestOutcome<PullRequestComment>> Comment(
        Integration forge,
        long user,
        string repository,
        string number,
        string body,
        string? parent,
        string? path,
        long? line)
    {
        var provider = integrations.ProviderFor(forge);
        var fullName = IntegrationService.RepositoryOf(forge, repository);
        var posted = await provider.CommentPullRequest(fullName, number, body, parent, path, line);
        if (posted.Value is not null)
            await CountComment(provider, forge, user, fullName, number);

        return posted;
    }


    // `comment` is the first comment of the thread. Null once done
    public Task<PullRequestRefusal?> ResolveThread(
        Integration forge,
        string repository,
        string number,
        string comment,
        bool resolved) =>
        integrations.ProviderFor(forge)
            .ResolveThread(IntegrationService.RepositoryOf(forge, repository), number, comment, resolved);


    public static object CommentPayload(PullRequestComment comment) =>
        new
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
    public async Task<Dictionary<string, object?>> ContentPayload(
        long forge,
        PullRequestContent content,
        bool unresolved = false)
    {
        var comments = unresolved ? content.Comments.Where(comment => !comment.Resolved) : content.Comments;
        var payload = SummaryPayload(content.PullRequest, await StoredIds(forge, content.PullRequest.Repository));
        payload["description"] = content.Description;
        payload["files"] = content.Files?.Select(file => new
            {
                path = file.Path,
                previous_path = file.PreviousPath,
                status = file.Status,
                lines_added = file.LinesAdded,
                lines_removed = file.LinesRemoved,
            })
            .ToList();
        payload["comments"] = comments.Select(CommentPayload).ToList();

        return payload;
    }


    // Of one repository
    public async Task<List<Dictionary<string, object?>>> SearchPayload(
        long forge,
        IReadOnlyList<PullRequestData> pullRequests)
    {
        if (pullRequests.Count == 0)
            return [];

        var stored = await StoredIds(forge, pullRequests[0].Repository);
        return
        [
            .. pullRequests.Select(pullRequest =>
            {
                var payload = SummaryPayload(pullRequest, stored);
                payload["comment_count"] = pullRequest.CommentCount;
                payload["reviewers"] = pullRequest.Reviewers.Values.Select(reviewer => new
                    {
                        name = reviewer.Name,
                        status = reviewer.Status,
                    })
                    .ToList();
                return payload;
            })
        ];
    }


    async Task CountComment(IPullRequestProvider provider, Integration forge, long user, string fullName, string number)
    {
        if (await FindStored(forge, fullName, number) is null)
            return;

        if (await provider.PullRequest(fullName, number) is { } current)
            await Record(forge, user, current, commented, row => row.CommentCount = current.CommentCount);
    }


    // Only the field changed from Tower is stored: the next sync still announces what others changed meanwhile
    async Task Record(
        Integration forge,
        long user,
        PullRequestData current,
        IPullRequestChangeDetector detector,
        Action<PullRequest> store)
    {
        if (await FindStored(forge, current.Repository, current.ExternalId) is not { } row)
            return;

        var changes = detector.Detect(
            row.ToState(new Dictionary<string, PullRequestReviewer>()),
            new PullRequestState(current, row.PipelineStatus));
        store(row);
        await row.SaveAsync();

        var lines = new List<History>();
        foreach (var change in changes)
            lines.Add(await integrationEvents.LogPullRequest(forge, row, change, HistoryService.OriginUser, user));
        await integrationEvents.Announce(lines);
    }


    static Task<PullRequest?> FindStored(Integration forge, string fullName, string number) =>
        PullRequest.FindWhereAsync(
            new Dictionary<string, object?>
            {
                ["integration"] = forge.Id,
                ["repository"] = fullName,
                ["external_id"] = number,
            });


    // `id` is null when Tower does not follow it
    static Dictionary<string, object?>
        SummaryPayload(PullRequestData pullRequest, IReadOnlyDictionary<string, long> stored) =>
        new()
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
    static async Task<IReadOnlyDictionary<string, long>> StoredIds(long forge, string repository)
    {
        var rows = await PullRequest.Select()
            .Where("integration", forge)
            .Where("repository", repository)
            .FetchAsync();

        return rows.ToDictionary(row => row.ExternalId, row => row.Id);
    }


    // Keeps the sections of a unified diff whose file, before or after, is at this path or under it
    static string OnlyPath(string diff, string path)
    {
        path = path.Trim('/');

        return string.Concat(
            DiffSection()
                .Split(diff)
                .Where(section =>
                {
                    var files = DiffFiles().Match(section);
                    return files.Success && new[] { files.Groups[1].Value, files.Groups[2].Value }.Any(file =>
                        file == path || file.StartsWith($"{path}/", StringComparison.Ordinal));
                }));
    }


    [GeneratedRegex(@"^(?=diff --git )", RegexOptions.Multiline)]
    private static partial Regex DiffSection();


    [GeneratedRegex(@"^diff --git a/(.+?) b/(.+?)$", RegexOptions.Multiline)]
    private static partial Regex DiffFiles();
}
