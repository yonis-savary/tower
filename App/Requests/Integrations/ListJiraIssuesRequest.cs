using App.Domain.Integrations.Jira;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Integrations;

public sealed class ListJiraIssuesRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["profile"] = Param.Integer().Optional(),
                // Assigned to the Jira account of the integration
                ["mine"] = Param.Boolean().Optional(),
                ["status_category"] = Param.String()
                    .InArray(JiraIssueData.Categories)
                    .Optional(),
            });
}
