using System.Text.RegularExpressions;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Integrations;

public sealed partial class SaveJiraRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                // Jira Cloud only: the token is sent to this host, which must not be any address a user types
                ["site"] = Param.String()
                    .WithValueCondition(
                        site => Site().IsMatch((string)site!),
                        "{key} must be the address of a Jira Cloud site, like https://my-team.atlassian.net"),
                ["email"] = Param.Email(),
                // Left out or empty, the current token is kept
                ["token"] = Param.String(nullable: true).Optional(),
            });


    public string? Token() => Validated<string?>("token") is { Length: > 0 } token ? token : null;


    [GeneratedRegex(@"^https://[a-z0-9][a-z0-9-]*\.atlassian\.net$")]
    private static partial Regex Site();
}
