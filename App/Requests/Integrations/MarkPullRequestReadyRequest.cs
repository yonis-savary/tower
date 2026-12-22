using App.Requests.Rules;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Integrations;

public sealed class MarkPullRequestReadyRequest : Request
{
    public override Rule GetRules() => Param.Object(new() { [ForgeSource.Key] = ForgeSource.Param() });
}
