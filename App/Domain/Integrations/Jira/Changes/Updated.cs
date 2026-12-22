namespace App.Domain.Integrations.Jira.Changes;

public sealed class Updated : IJiraIssueChangeDetector
{
    public IReadOnlyList<IntegrationChange> Detect(JiraIssueData before, JiraIssueData after)
    {
        var fields = new List<string>();
        if (before.Summary != after.Summary)
            fields.Add("summary");
        if (before.IssueType != after.IssueType)
            fields.Add("issue_type");

        return fields.Count == 0
            ? []
            :
            [
                new IntegrationChange(
                    "jira.issue.updated",
                    new Dictionary<string, object?>
                    {
                        ["fields"] = fields,
                        ["previous_summary"] = before.Summary,
                    })
            ];
    }
}
