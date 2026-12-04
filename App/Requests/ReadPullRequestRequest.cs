using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests;

public sealed class ReadPullRequestRequest : Request
{
    // Only the comments of the threads still open
    public override Rule GetRules() => Param.Object(new() { ["unresolved"] = Param.Boolean().Optional() });

    public bool Unresolved() => Validated<bool?>("unresolved") ?? false;
}
