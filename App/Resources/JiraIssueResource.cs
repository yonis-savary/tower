using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys(
    "priority",
    "sprint_id",
    "sprint_name",
    "sprint_state",
    "assignee_id",
    "assignee_name",
    "assignee_avatar",
    "parent")]
public sealed class JiraIssueResource : ModelResource<JiraIssue>
{
    public override object ToOutput(JiraIssue issue) =>
        new
        {
            id = issue.Id,
            key = issue.IssueKey,
            summary = issue.Summary,
            url = issue.Url,
            project = issue.Project,
            issue_type = issue.IssueType,
            priority = issue.Priority,
            status_id = issue.StatusId,
            status = issue.Status,
            status_category = issue.StatusCategory,
            sprint_id = issue.SprintId,
            sprint_name = issue.SprintName,
            sprint_state = issue.SprintState,
            assignee_id = issue.AssigneeId,
            assignee_name = issue.AssigneeName,
            assignee_avatar = issue.AssigneeAvatar,
            // The issue of a subtask
            parent = issue.Parent,
            // False for an issue no profile shows anymore, kept for its task
            tracked = issue.Tracked,
            profiles = (issue.Profiles.IsLoaded ? issue.Profiles.Values : issue.Profiles.Load())
                .Select(link => link.JiraProfile)
                .ToList(),
        };
}
