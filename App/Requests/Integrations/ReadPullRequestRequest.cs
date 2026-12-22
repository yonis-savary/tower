using App.Requests.Rules;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Integrations;

public sealed class ReadPullRequestRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                [ForgeSource.Key] = ForgeSource.Param(),
                // Only the comments of the threads still open
                ["unresolved"] = Param.Boolean().Optional(),
            });


    public bool Unresolved() => Validated<bool?>("unresolved") ?? false;
}
