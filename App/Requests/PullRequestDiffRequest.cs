using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests;

public sealed class PullRequestDiffRequest : Request
{
    // A file, or a directory for every file under it
    public override Rule GetRules() => Param.Object(new() { ["path"] = Param.String().Optional() });
}
