using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests;

public sealed class ResolvePullRequestThreadRequest : Request
{
    // false reopens it
    public override Rule GetRules() => Param.Object(new() { ["resolved"] = Param.Boolean() });
}
