using App.Domain.Histories;
using App.Models;
using Cube.Data;
using Cube.Data.Sql;
using Cube.Env.Logging;
using Microsoft.Extensions.Logging;

namespace App.Domain.Integrations;

// Brings the stored pull requests in line with the forge, and writes the differences in the history
public sealed class PullRequestSync(Database database, IntegrationService integrations, IntegrationEvents events)
{
    const int MaxErrorLength = 500;

    static readonly IReadOnlyList<string> UnfinishedPipelines =
        [PullRequestData.PipelinePending, PullRequestData.PipelineRunning];

    sealed record OpenPullRequest(PullRequestData PullRequest, string Pipeline);

    sealed record ClosedPullRequest(PullRequest Row, PullRequestData? Final);

    sealed record ForgeReading(
        IReadOnlyDictionary<string, PullRequest> Stored,
        IReadOnlyList<OpenPullRequest> Open,
        IReadOnlyList<ClosedPullRequest> Closed);

    Bunch<IPullRequestChangeDetector>? detectors;


    public async Task SyncAll()
    {
        var forges = await Integration.Select()
            .Where("type", IntegrationService.ForgeTypes)
            .FetchAsync();

        foreach (var integration in forges)
            await Sync(integration);
    }


    public async Task Sync(Integration integration)
    {
        try
        {
            // Everything is read first: a failing forge must leave the stored state untouched
            var reading = await Read(integration, integrations.ProviderFor(integration));
            var lines = await database.TransactionAsync(_ => Apply(integration, reading));
            await events.Announce(lines);
            integration.LastSyncedAt = DateTime.UtcNow;
            integration.LastError = null;
        }
        catch (Exception exception)
        {
            Logger.Instance.LogError(
                exception,
                "The sync of the {Type} integration {Integration} failed",
                integration.Type,
                integration.Id);
            integration.LastError = exception.Message.Length > MaxErrorLength
                ? exception.Message[..MaxErrorLength]
                : exception.Message;
        }

        await integration.SaveAsync();
    }


    // Stored right away, so the next sync does not announce it a second time
    public async Task Follow(Integration integration, PullRequestData pullRequest, long user)
    {
        var known = await PullRequest.ExistsWhereAsync(
            new Dictionary<string, object?>
            {
                ["integration"] = integration.Id,
                ["repository"] = pullRequest.Repository,
                ["external_id"] = pullRequest.ExternalId,
            });
        if (known)
            return;

        // Pending: the next sync reads the pipeline the forge starts on opening
        var row = await Store(integration, null, pullRequest, PullRequestData.PipelinePending);
        await StoreReviewers(row, pullRequest);
        await events.Announce(
        [
            await events.LogPullRequest(
                integration,
                row,
                new IntegrationChange("pr.opened"),
                HistoryService.OriginUser,
                user)
        ]);
    }


    async Task<ForgeReading> Read(Integration integration, IPullRequestProvider provider)
    {
        var rows = await PullRequest.Select()
            .Where("integration", integration.Id)
            .FetchAsync();
        var stored = rows.ToDictionary(row => Key(row.Repository, row.ExternalId));

        var open = new List<OpenPullRequest>();
        var seen = new HashSet<string>();
        foreach (var pullRequest in await provider.OpenPullRequests())
        {
            var key = Key(pullRequest.Repository, pullRequest.ExternalId);
            seen.Add(key);
            open.Add(
                new OpenPullRequest(pullRequest, await Pipeline(provider, pullRequest, stored.GetValueOrDefault(key))));
        }

        var closed = new List<ClosedPullRequest>();
        foreach (var (key, row) in stored)
        {
            if (!seen.Contains(key) && row.State == PullRequestData.StateOpen)
                closed.Add(new ClosedPullRequest(row, await provider.PullRequest(row.Repository, row.ExternalId)));
        }

        return new ForgeReading(stored, open, closed);
    }


    // Each status is one more call to the forge: only asked when it can have changed
    static async Task<string> Pipeline(IPullRequestProvider provider, PullRequestData pullRequest, PullRequest? row)
    {
        if (row is not null && row.SourceCommit == pullRequest.SourceCommit
                            && !UnfinishedPipelines.Contains(row.PipelineStatus))
            return row.PipelineStatus;

        return await provider.PipelineStatus(pullRequest.Repository, pullRequest.ExternalId);
    }


    // The lines to announce
    async Task<List<History>> Apply(Integration integration, ForgeReading reading)
    {
        // The first run is the reference: it would otherwise log every existing pull request
        var logChanges = integration.LastSyncedAt is not null;
        var reviewers = await StoredReviewers(integration);
        var lines = new List<History>();

        foreach (var (pullRequest, pipeline) in reading.Open)
        {
            var row = reading.Stored.GetValueOrDefault(Key(pullRequest.Repository, pullRequest.ExternalId));
            var before = row?.ToState(
                reviewers.GetValueOrDefault(row.Id) ?? new Dictionary<string, PullRequestReviewer>());
            var found = before is null
                ? [new IntegrationChange("pr.opened")]
                : Detect(before, new PullRequestState(pullRequest, pipeline));

            var saved = await Store(integration, row, pullRequest, pipeline);
            if (before is null || Statuses(before.PullRequest.Reviewers) != Statuses(pullRequest.Reviewers))
                await StoreReviewers(saved, pullRequest);

            if (logChanges)
                foreach (var change in found)
                    lines.Add(await events.LogPullRequest(integration, saved, change));
        }

        foreach (var (row, final) in reading.Closed)
        {
            var saved = row;
            if (final is not null)
            {
                saved = await Store(integration, row, final, row.PipelineStatus);
                await StoreReviewers(saved, final);
            }
            else
            {
                await Forget(row);
            }

            if (logChanges)
                lines.Add(await events.LogPullRequest(integration, saved, Closing(final)));
        }

        return lines;
    }


    List<IntegrationChange> Detect(PullRequestState before, PullRequestState after)
    {
        detectors ??= Bunch.FromImplements<IPullRequestChangeDetector>();
        return [.. detectors.SelectMany(detector => detector.Detect(before, after))];
    }


    static IntegrationChange Closing(PullRequestData? final) =>
        final?.State == PullRequestData.StateMerged
            ? new IntegrationChange("pr.merged")
            : new IntegrationChange("pr.declined", new Dictionary<string, object?> { ["state"] = final?.State });


    static Task<PullRequest> Store(
        Integration integration,
        PullRequest? row,
        PullRequestData pullRequest,
        string pipeline)
    {
        row ??= new PullRequest
        {
            Workspace = integration.Workspace,
            Integration = integration.Id,
            ExternalId = pullRequest.ExternalId,
            Repository = pullRequest.Repository,
        };
        row.SourceBranch = pullRequest.SourceBranch;
        row.TargetBranch = pullRequest.TargetBranch;
        row.SourceCommit = pullRequest.SourceCommit;
        row.Url = pullRequest.Url;
        row.Title = pullRequest.Title;
        row.Author = pullRequest.Author;
        row.State = pullRequest.State;
        row.Draft = pullRequest.Draft;
        row.CommentCount = pullRequest.CommentCount;
        row.PipelineStatus = pipeline;
        row.SyncedAt = DateTime.UtcNow;

        return row.SaveAsync();
    }


    static string Statuses(IReadOnlyDictionary<string, PullRequestReviewer> reviewers) =>
        string.Join(
            ",",
            reviewers.OrderBy(reviewer => reviewer.Key, StringComparer.Ordinal)
                .Select(reviewer => $"{reviewer.Key}={reviewer.Value.Status}"));


    // By pull request id, then external user id
    static async Task<Dictionary<long, Dictionary<string, PullRequestReviewer>>> StoredReviewers(
        Integration integration)
    {
        var pullRequests = Query.Select("pull_request")
            .SelectField("id", "pull_request")
            .Where("integration", integration.Id, table: "pull_request");
        var approvals = await PullRequestApprovals.Select()
            .Where("pull_request", pullRequests, "IN")
            .FetchAsync();

        var reviewers = new Dictionary<long, Dictionary<string, PullRequestReviewer>>();
        foreach (var approval in approvals)
        {
            if (!reviewers.TryGetValue(approval.PullRequest, out var ofPullRequest))
                reviewers[approval.PullRequest] = ofPullRequest = [];
            ofPullRequest[approval.ExternalUserId] = new PullRequestReviewer(approval.DisplayName, approval.Status);
        }

        return reviewers;
    }


    static async Task StoreReviewers(PullRequest row, PullRequestData pullRequest)
    {
        await PullRequestApprovals.Delete()
            .Where("pull_request", row.Id)
            .ExecuteAsync();
        foreach (var (id, reviewer) in pullRequest.Reviewers)
        {
            await new PullRequestApprovals
            {
                PullRequest = row.Id,
                ExternalUserId = id,
                DisplayName = reviewer.Name,
                Status = reviewer.Status,
            }.SaveAsync();
        }
    }


    static async Task Forget(PullRequest row)
    {
        await PullRequestApprovals.Delete()
            .Where("pull_request", row.Id)
            .ExecuteAsync();
        await PullRequest.DeleteIdAsync(row.Id);
    }


    static string Key(string repository, string externalId) => $"{repository}#{externalId}";
}
