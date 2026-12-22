using App.Requests.Rules;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Integrations;

public sealed class UpdatePullRequestDescriptionRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                [ForgeSource.Key] = ForgeSource.Param(),
                ["description"] = Param.String(),
            });
}
