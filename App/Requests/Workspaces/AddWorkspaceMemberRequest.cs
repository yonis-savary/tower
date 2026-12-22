using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Workspaces;

public sealed class AddWorkspaceMemberRequest : Request
{
    public override Rule GetRules() => Param.Object(new() { ["email"] = Param.Email() });
}
