namespace App.Domain.Integrations.Jira.Changes;

public sealed class PriorityChanged : IJiraIssueChangeDetector
{
    public IReadOnlyList<IntegrationChange> Detect(JiraIssueData before, JiraIssueData after) =>
        before.Priority == after.Priority
            ? []
            :
            [
                new IntegrationChange(
                    "jira.issue.priority_changed",
                    new Dictionary<string, object?>
                    {
                        ["from"] = before.Priority,
                        ["to"] = after.Priority,
                    })
            ];
}
