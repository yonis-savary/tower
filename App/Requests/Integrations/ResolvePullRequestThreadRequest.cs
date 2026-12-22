using App.Requests.Rules;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Integrations;

public sealed class ResolvePullRequestThreadRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                [ForgeSource.Key] = ForgeSource.Param(),
                // false reopens it
                ["resolved"] = Param.Boolean(),
            });
}
