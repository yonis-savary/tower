namespace App.Domain.Integrations.Jira.Changes;

public sealed class SprintChanged : IJiraIssueChangeDetector
{
    public IReadOnlyList<IntegrationChange> Detect(JiraIssueData before, JiraIssueData after) =>
        before.Sprint?.Id == after.Sprint?.Id
            ? []
            :
            [
                new IntegrationChange(
                    "jira.issue.sprint_changed",
                    new Dictionary<string, object?>
                    {
                        ["from"] = before.Sprint?.Name,
                        ["to"] = after.Sprint?.Name,
                    })
            ];
}
