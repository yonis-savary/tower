using System.Collections.Concurrent;
using App.Models;
using Cube.Data;
using Cube.Data.Sql;
using Cube.Env.Logging;
using Microsoft.Extensions.Logging;

namespace App.Domain.Integrations.Jira;

// Brings the stored issues in line with the boards of the profiles, and writes in the history what changed for the
// account of the token
public sealed class JiraIssueSync(Database database, IntegrationService integrations, IntegrationEvents events)
{
    const int MaxErrorLength = 500;

    // Two runs at once would both insert the issues new to the stored state: the second one waits
    static readonly ConcurrentDictionary<long, SemaphoreSlim> Locks = new();

    // `Final` is its last reading, only for an issue of the account
    sealed record LeftIssue(JiraIssue Row, JiraIssueData? Final, IReadOnlyList<string> DoneStatuses);

    sealed record JiraReading(
        JiraUser Account,
        IReadOnlyList<JiraProfile> Profiles,
        IReadOnlyDictionary<long, JiraProfileReading> Readings,
        IReadOnlyDictionary<string, JiraIssue> Stored,
        IReadOnlyList<JiraIssueData> Board,
        IReadOnlyDictionary<string, List<long>> ProfilesOf,
        IReadOnlyList<LeftIssue> Left);

    Bunch<IJiraIssueChangeDetector>? detectors;


    public async Task SyncAll()
    {
        var jiraIntegrations = await Integration.Select()
            .Where("type", IntegrationService.TypeJira)
            .FetchAsync();

        foreach (var integration in jiraIntegrations)
            await Sync(integration);
    }


    public async Task Sync(Integration integration)
    {
        var gate = Locks.GetOrAdd(integration.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            // The run that held the lock has changed it: last_synced_at decides what is announced
            var current = await Integration.FindAsync(integration.Id) ?? integration;
            await SyncUnlocked(current);

            integration.Settings = current.Settings;
            integration.LastSyncedAt = current.LastSyncedAt;
            integration.LastError = current.LastError;
        }
        finally
        {
            gate.Release();
        }
    }


    async Task SyncUnlocked(Integration integration)
    {
        try
        {
            // Everything is read first: a failing Jira must leave the stored state untouched
            var reading = await Read(integration, integrations.JiraProviderFor(integration));
            var lines = await database.TransactionAsync(_ => Apply(integration, reading));
            await events.Announce(lines);
            integration.LastSyncedAt = DateTime.UtcNow;
            integration.LastError = null;
        }
        catch (Exception exception)
        {
            Logger.Instance.LogError(
                exception,
                "The sync of the Jira integration {Integration} failed",
                integration.Id);
            integration.LastError = exception.Message.Length > MaxErrorLength
                ? exception.Message[..MaxErrorLength]
                : exception.Message;
        }

        await integration.SaveAsync();
    }


    async Task<JiraReading> Read(Integration integration, JiraProvider provider)
    {
        var account = await provider.Myself();
        var rows = await JiraIssue.Select()
            .Where("integration", integration.Id)
            .FetchAsync();
        var stored = rows.ToDictionary(row => row.ExternalId);

        var profiles = await JiraProfile.Select()
            .Where("integration", integration.Id)
            .Order("id", "ASC")
            .FetchAsync();
        var readings = new Dictionary<long, JiraProfileReading>();
        var board = new List<JiraIssueData>();
        var onBoard = new HashSet<string>();
        var profilesOf = new Dictionary<string, List<long>>();
        foreach (var profile in profiles)
        {
            var reading = readings[profile.Id] = await ReadProfile(provider, profile);
            foreach (var issue in reading.Issues)
            {
                if (onBoard.Add(issue.ExternalId))
                    board.Add(issue);
                foreach (var shown in issue.Subtasks.Prepend(issue))
                {
                    profilesOf.TryAdd(shown.ExternalId, []);
                    profilesOf[shown.ExternalId].Add(profile.Id);
                }
            }
        }

        // A board without a filter on them also lists the subtasks on their own: they are stored under their parent only
        var subtasks = board.SelectMany(issue => issue.Subtasks)
            .Select(subtask => subtask.ExternalId)
            .ToHashSet();
        board.RemoveAll(issue => subtasks.Contains(issue.ExternalId));

        var linked = await JiraProfileService.ProfilesByIssue(integration.Id);
        var left = new List<LeftIssue>();
        foreach (var (externalId, row) in stored)
        {
            if (!row.Tracked || profilesOf.ContainsKey(externalId))
                continue;

            var doneStatuses = linked.GetValueOrDefault(row.Id, [])
                .SelectMany(profile => readings.GetValueOrDefault(profile)?.DoneStatuses ?? [])
                .ToList();
            // Only the issues of the account are announced: the others need no last reading
            var final = row.Parent is null && row.AssigneeId == account.AccountId
                ? await provider.Issue(row.IssueKey)
                : null;
            left.Add(new LeftIssue(row, final, doneStatuses));
        }

        // A parent can only be deleted once its subtasks are
        return new JiraReading(
            account,
            profiles,
            readings,
            stored,
            board,
            profilesOf,
            [.. left.OrderBy(issue => issue.Row.Parent is null)]);
    }


    static async Task<JiraProfileReading> ReadProfile(JiraProvider provider, JiraProfile profile)
    {
        var columns = await provider.BoardColumns(profile.Board);
        // The last column of the board is its "done", whatever the category Jira gives its statuses
        IReadOnlyList<string> doneStatuses = columns.Count == 0 ? [] : columns[^1].StatusIds;

        return new JiraProfileReading(
            await provider.BoardName(profile.Board),
            columns,
            doneStatuses,
            await provider.BoardIssues(profile.Board, profile.Jql, doneStatuses));
    }


    // The lines to announce
    async Task<List<History>> Apply(Integration integration, JiraReading reading)
    {
        // The first run is the reference, and so is the first one knowing the account: it would otherwise log every
        // existing issue
        var logChanges = integration.LastSyncedAt is not null
                         && IntegrationService.JiraAccountOf(integration) is not null;
        // Likewise, the issues a new profile brings were not assigned in the meantime
        var referenceProfiles = reading.Profiles.Where(profile => profile.SyncedAt is not null)
            .Select(profile => profile.Id)
            .ToHashSet();
        var account = reading.Account.AccountId;
        integration.Settings = new Dictionary<string, object?>(integration.SettingValues) { ["account"] = account };
        foreach (var profile in reading.Profiles)
            await StoreProfile(profile, reading.Readings[profile.Id]);

        var lines = new List<History>();
        // An issue can be read both on its own and as the subtask of another: keyed by row, it is linked once
        var links = new Dictionary<long, List<long>>();

        foreach (var issue in reading.Board)
        {
            var row = reading.Stored.GetValueOrDefault(issue.ExternalId);
            var known = row is { Tracked: true };
            var found = ChangesOf(known ? row!.ToData() : null, issue, account);

            row ??= New(integration);
            row.CopyFrom(issue);
            // A subtask whose parent left the board is shown on its own: it must not keep the parent from being deleted
            row.Parent = null;
            row.Tracked = true;
            await row.SaveAsync();
            var shownBy = reading.ProfilesOf[issue.ExternalId];
            links[row.Id] = shownBy;

            if (logChanges && (known || shownBy.Any(referenceProfiles.Contains)))
                foreach (var change in found)
                    lines.Add(await events.LogIssue(row, change));

            foreach (var subtask in issue.Subtasks)
            {
                var saved = await StoreSubtask(
                    integration,
                    reading.Stored.GetValueOrDefault(subtask.ExternalId),
                    subtask,
                    row);
                links[saved.Id] = reading.ProfilesOf[subtask.ExternalId];
            }
        }

        await Relink(reading.Profiles, links);

        foreach (var (row, final, doneStatuses) in reading.Left)
        {
            var wasMine = row.Parent is null && row.AssigneeId == account;
            if (final is not null)
                row.CopyFrom(final);

            if (logChanges && wasMine)
                lines.Add(await events.LogIssue(row, Leaving(final, doneStatuses)));

            // A task keeps showing the status of its issue: the row stays, only out of the profiles
            if (!await TaskModel.ExistsWhereAsync(new Dictionary<string, object?> { ["jira_issue"] = row.Id }))
            {
                await JiraIssue.DeleteIdAsync(row.Id);
                continue;
            }

            row.Tracked = false;
            row.Parent = null;
            await row.SaveAsync();
        }

        return lines;
    }


    // `links` are the ids of the profiles showing each issue, by issue id
    static async Task Relink(IReadOnlyList<JiraProfile> profiles, Dictionary<long, List<long>> links)
    {
        if (profiles.Count > 0)
            await JiraIssueProfile.Delete()
                .WhereIn("jira_profile", profiles.Select(profile => (object?)profile.Id).ToList())
                .ExecuteAsync();

        foreach (var (issue, profileIds) in links)
        foreach (var profile in profileIds.Distinct())
            await new JiraIssueProfile
            {
                JiraIssue = issue,
                JiraProfile = profile,
            }.SaveAsync();
    }


    // A subtask is shown on the board, never announced
    static Task<JiraIssue> StoreSubtask(
        Integration integration,
        JiraIssue? row,
        JiraIssueData subtask,
        JiraIssue parent)
    {
        row ??= New(integration);
        row.CopyFrom(subtask);
        row.Parent = parent.Id;
        row.Tracked = true;

        return row.SaveAsync();
    }


    IReadOnlyList<IntegrationChange> ChangesOf(JiraIssueData? before, JiraIssueData after, string account)
    {
        // The other issues of the board are shown, never announced
        var wasMine = before?.Assignee?.AccountId == account;
        var isMine = after.Assignee?.AccountId == account;

        if (isMine && !wasMine)
            return [new IntegrationChange("jira.issue.assigned")];
        if (wasMine && !isMine)
            return
            [
                new IntegrationChange(
                    "jira.issue.unassigned",
                    new Dictionary<string, object?>
                    {
                        ["status"] = after.Status,
                        ["assignee"] = after.Assignee?.Name,
                    })
            ];
        if (!isMine)
            return [];

        detectors ??= Bunch.FromImplements<IJiraIssueChangeDetector>();
        return [.. detectors.SelectMany(detector => detector.Detect(before!, after))];
    }


    static IntegrationChange Leaving(JiraIssueData? final, IReadOnlyList<string> doneStatuses) =>
        final is not null
        && (final.StatusCategory == JiraIssueData.CategoryDone || doneStatuses.Contains(final.StatusId))
            ? new IntegrationChange("jira.issue.done", new Dictionary<string, object?> { ["status"] = final.Status })
            : new IntegrationChange(
                "jira.issue.unassigned",
                new Dictionary<string, object?> { ["status"] = final?.Status });


    static async Task StoreProfile(JiraProfile profile, JiraProfileReading reading)
    {
        profile.BoardName = reading.BoardName;
        profile.StoreColumns(reading.Columns);
        profile.DoneStatuses = reading.DoneStatuses.Cast<object?>().ToList();
        profile.SyncedAt = DateTime.UtcNow;
        await profile.SaveAsync();
    }


    static JiraIssue New(Integration integration) =>
        new()
        {
            Workspace = integration.Workspace,
            Integration = integration.Id,
        };
}
