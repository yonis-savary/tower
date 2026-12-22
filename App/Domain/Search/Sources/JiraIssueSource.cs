using App.Domain.Integrations.Jira;
using App.Models;
using Cube.Data.Sql;

namespace App.Domain.Search.Sources;

public sealed class JiraIssueSource : SearchSource<JiraIssue>
{
    public override string Type => "jira_issue";

    public override int Position => 20;

    public override string? Section => "jira";


    protected override Query<JiraIssue> Matching(long workspace, string pattern) =>
        JiraIssue.Select()
            .Where("workspace", workspace)
            .WhereGroup(query => query
                .Where("issue_key", pattern, "LIKE")
                .Or()
                .Where("summary", pattern, "LIKE"));


    // An issue no profile tracks any more is only kept for the task linked to it: it counts as done
    protected override Query<JiraIssue>? RestrictToDone(Query<JiraIssue> query, bool done) =>
        done
            ? query.WhereGroup(group => group
                .Where("tracked", false)
                .Or()
                .Where("status_category", JiraIssueData.CategoryDone))
            : query.Where("tracked", true).Where("status_category", JiraIssueData.CategoryDone, "<>");


    protected override SearchResult ToResult(JiraIssue model) =>
        new(
            Type,
            model.Id,
            model.Summary,
            $"{model.IssueKey} · {model.Status}",
            model.Url,
            !model.Tracked || model.StatusCategory == JiraIssueData.CategoryDone);
}
