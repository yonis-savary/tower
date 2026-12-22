using System.Text.RegularExpressions;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Integrations;

public sealed partial class SaveBitbucketRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["workspace"] = Param.String()
                    .WithValueCondition(
                        workspace => Slug().IsMatch((string)workspace!),
                        "{key} must be the slug of a Bitbucket workspace"),
                ["email"] = Param.Email(),
                // Left out or empty, the current token is kept
                ["token"] = Param.String(nullable: true).Optional(),
            });


    public string? Token() => Validated<string?>("token") is { Length: > 0 } token ? token : null;


    [GeneratedRegex(@"^[A-Za-z0-9._-]+$")]
    private static partial Regex Slug();
}
