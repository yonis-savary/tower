namespace App.Domain.Integrations.Jira.Changes;

public sealed class StatusChanged : IJiraIssueChangeDetector
{
    public IReadOnlyList<IntegrationChange> Detect(JiraIssueData before, JiraIssueData after) =>
        before.StatusId == after.StatusId
            ? []
            :
            [
                new IntegrationChange(
                    "jira.issue.status_changed",
                    new Dictionary<string, object?>
                    {
                        ["from"] = before.Status,
                        ["to"] = after.Status,
                        ["from_category"] = before.StatusCategory,
                        ["to_category"] = after.StatusCategory,
                    })
            ];
}
