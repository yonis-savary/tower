using App.Domain.Events;
using App.Domain.Histories;
using App.Models;

namespace App.Domain.Integrations;

public sealed class IntegrationEvents(HistoryService history, EventAnnouncer announcer)
{
    public const string SourceJira = "jira";


    public Task<History> LogPullRequest(
        Integration forge,
        PullRequest row,
        IntegrationChange change,
        string origin = HistoryService.OriginIntegration,
        long? user = null) =>
        history.Log(
            row.Workspace,
            change.Type,
            With(
                new Dictionary<string, object?>
                {
                    ["source"] = forge.Type,
                    ["id"] = row.ExternalId,
                    ["repository"] = row.Repository,
                    ["title"] = row.Title,
                    ["url"] = row.Url,
                },
                change),
            origin,
            user);


    public Task<History> LogIssue(
        JiraIssue row,
        IntegrationChange change,
        string origin = HistoryService.OriginIntegration,
        long? user = null) =>
        history.Log(
            row.Workspace,
            change.Type,
            With(
                new Dictionary<string, object?>
                {
                    ["source"] = SourceJira,
                    ["key"] = row.IssueKey,
                    ["summary"] = row.Summary,
                    ["url"] = row.Url,
                },
                change),
            origin,
            user);


    // Only once the lines are committed: the deliveries are written against them
    public async Task Announce(IEnumerable<History> lines)
    {
        foreach (var line in lines)
            await announcer.Announce(line.Workspace, line.Id, line.Type, line.Details);
    }


    static Dictionary<string, object?> With(Dictionary<string, object?> details, IntegrationChange change)
    {
        foreach (var (key, value) in change.Details ?? new Dictionary<string, object?>())
            details[key] = value;

        return details;
    }
}
