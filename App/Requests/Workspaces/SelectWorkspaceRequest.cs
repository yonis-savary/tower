using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Workspaces;

public sealed class SelectWorkspaceRequest : Request
{
    public override Rule GetRules() => Param.Object(new() { ["workspace"] = Param.Integer() });
}
