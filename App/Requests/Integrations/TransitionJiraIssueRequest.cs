using System.Text.RegularExpressions;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Integrations;

public sealed partial class TransitionJiraIssueRequest : Request
{
    // From listJiraIssueTransitions
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["transition"] = Param.String()
                    .WithValueCondition(
                        transition => Digits().IsMatch((string)transition!),
                        "{key} must be the id of a Jira transition"),
            });


    [GeneratedRegex(@"^\d+$")]
    private static partial Regex Digits();
}
