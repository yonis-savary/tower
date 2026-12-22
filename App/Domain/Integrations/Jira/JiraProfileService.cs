using App.Models;
using Cube.Data;
using Cube.Data.Sql;

namespace App.Domain.Integrations.Jira;

public sealed class JiraProfileService(Database database)
{
    // Oldest first
    public Task<Bunch<JiraProfile>> ListFor(long workspace) =>
        JiraProfile.Select()
            .Where("workspace", workspace)
            .Order("id", "ASC")
            .ToBunchAsync();


    public Task<JiraProfile?> Find(long workspace, long id) =>
        JiraProfile.FindWhereAsync(
            new Dictionary<string, object?>
            {
                ["id"] = id,
                ["workspace"] = workspace,
            });


    public Task<JiraProfile> Create(Integration integration, string? name, long board, string? jql) =>
        new JiraProfile
        {
            Workspace = integration.Workspace,
            Integration = integration.Id,
            Name = name,
            Board = board,
            Jql = jql,
            Columns = new List<object?>(),
            DoneStatuses = new List<object?>(),
            CreatedAt = DateTime.UtcNow,
        }.SaveAsync();


    public Task<JiraProfile> Update(JiraProfile profile, string? name, long board, string? jql) =>
        database.TransactionAsync(async _ =>
        {
            // Another board or filter is read again from a new reference, as a new profile would be
            if (profile.Board != board || profile.Jql != jql)
            {
                await ForgetIssuesOf(profile);
                profile.BoardName = null;
                profile.Columns = new List<object?>();
                profile.DoneStatuses = new List<object?>();
                profile.SyncedAt = null;
            }

            profile.Name = name;
            profile.Board = board;
            profile.Jql = jql;
            return await profile.SaveAsync();
        });


    public Task Delete(JiraProfile profile) =>
        database.TransactionAsync(async _ =>
        {
            await ForgetIssuesOf(profile);
            await JiraProfile.DeleteIdAsync(profile.Id);
        });


    // The ids of the profiles showing each issue, by issue id
    public static async Task<Dictionary<long, List<long>>> ProfilesByIssue(long integration)
    {
        var profilesOfIntegration = Query.Select("jira_profile")
            .SelectField("id", "jira_profile")
            .Where("integration", integration, table: "jira_profile");
        var links = await JiraIssueProfile.Select()
            .WhereIn("jira_profile", profilesOfIntegration)
            .FetchAsync();

        var profiles = new Dictionary<long, List<long>>();
        foreach (var link in links)
        {
            profiles.TryAdd(link.JiraIssue, []);
            profiles[link.JiraIssue].Add(link.JiraProfile);
        }

        return profiles;
    }


    // The issues no other profile shows leave silently: the user changed what is followed, nothing happened in Jira
    static async Task ForgetIssuesOf(JiraProfile profile)
    {
        await JiraIssueProfile.Delete()
            .Where("jira_profile", profile.Id)
            .ExecuteAsync();

        var linked = Query.Select("jira_issue_profile").SelectField("jira_issue", "jira_issue_profile");
        var orphans = await JiraIssue.Select()
            .Where("integration", profile.Integration)
            .Where("tracked", true)
            .WhereNotIn("id", linked)
            .FetchAsync();

        var leaving = new List<object?>();
        foreach (var issue in orphans)
        {
            if (!await TaskModel.ExistsWhereAsync(new Dictionary<string, object?> { ["jira_issue"] = issue.Id }))
            {
                leaving.Add(issue.Id);
                continue;
            }

            // A task keeps showing the status of its issue: the row stays, only out of the profiles
            issue.Tracked = false;
            issue.Parent = null;
            await issue.SaveAsync();
        }

        if (leaving.Count == 0)
            return;

        // A parent can only be deleted once no subtask points to it
        await JiraIssue.Update()
            .Set("parent", null)
            .WhereIn("id", leaving)
            .ExecuteAsync();
        await JiraIssue.Delete()
            .WhereIn("id", leaving)
            .ExecuteAsync();
    }
}
