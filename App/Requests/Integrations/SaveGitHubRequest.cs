using System.Text.RegularExpressions;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Integrations;

public sealed partial class SaveGitHubRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["owner"] = Param.String()
                    .WithValueCondition(
                        owner => Login().IsMatch((string)owner!),
                        "{key} must be the login of a GitHub user or organization"),
                // Left out or empty, the current token is kept
                ["token"] = Param.String(nullable: true).Optional(),
            });


    public string? Token() => Validated<string?>("token") is { Length: > 0 } token ? token : null;


    // The rule of GitHub logins: letters, digits and inner single hyphens, 39 characters at most
    [GeneratedRegex(@"^(?=.{1,39}$)[A-Za-z0-9]+(-[A-Za-z0-9]+)*$")]
    private static partial Regex Login();
}
