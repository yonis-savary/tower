using App.Domain.Integrations.Jira;

namespace App.Models;

public partial class JiraIssue
{
    const int MaxSummaryLength = 500;


    public JiraIssue CopyFrom(JiraIssueData issue)
    {
        ExternalId = issue.ExternalId;
        IssueKey = issue.Key;
        Summary = issue.Summary.Length > MaxSummaryLength ? issue.Summary[..MaxSummaryLength] : issue.Summary;
        Url = issue.Url;
        Project = issue.Project;
        IssueType = issue.IssueType;
        Priority = issue.Priority;
        CopyStatusFrom(issue);
        SprintId = issue.Sprint?.Id;
        SprintName = issue.Sprint?.Name;
        SprintState = issue.Sprint?.State;
        AssigneeId = issue.Assignee?.AccountId;
        AssigneeName = issue.Assignee?.Name;
        AssigneeAvatar = issue.Assignee?.Avatar;

        return this;
    }


    public JiraIssue CopyStatusFrom(JiraIssueData issue)
    {
        StatusId = issue.StatusId;
        Status = issue.Status;
        StatusCategory = issue.StatusCategory;
        SyncedAt = DateTime.UtcNow;

        return this;
    }


    public JiraIssueData ToData() =>
        new(
            ExternalId,
            IssueKey,
            Summary,
            Url,
            Project,
            IssueType,
            Priority,
            StatusId,
            Status,
            StatusCategory,
            SprintId is null ? null : new JiraSprint(SprintId, SprintName ?? "", SprintState ?? ""),
            AssigneeId is null ? null : new JiraUser(AssigneeId, AssigneeName ?? "", AssigneeAvatar),
            []);
}
