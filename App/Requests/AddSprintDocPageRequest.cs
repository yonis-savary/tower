using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests;

public sealed class AddSprintDocPageRequest : Request
{
    public override Rule GetRules() => Param.Object(new() { ["page"] = Param.Integer() });
}
