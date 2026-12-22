using App.Requests.Rules;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Integrations;

public sealed class PullRequestDiffRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                [ForgeSource.Key] = ForgeSource.Param(),
                // A file, or a directory for every file under it
                ["path"] = Param.String().Optional(),
            });
}
