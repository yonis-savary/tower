using App.Requests.Rules;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Integrations;

public sealed class CreatePullRequestRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                [ForgeSource.Key] = ForgeSource.Param(),
                ["title"] = Param.String()
                    .WithValueCondition(
                        title => ((string)title!).Length is >= 1 and <= 255,
                        "{key} must contain between 1 and 255 characters"),
                ["source_branch"] = Param.String()
                    .WithValueCondition(
                        branch => (string)branch! != "",
                        "{key} must be the name of a pushed branch"),
                // The main branch of the repository when left out
                ["target_branch"] = Param.String()
                    .WithValueCondition(
                        branch => (string)branch! != "",
                        "{key} must be the name of a branch")
                    .Optional(),
                ["description"] = Param.String().Optional(),
                // A draft unless told otherwise
                ["draft"] = Param.Boolean().Optional(),
            });
}
