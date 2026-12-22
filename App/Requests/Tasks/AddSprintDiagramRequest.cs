using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Tasks;

public sealed class AddSprintDiagramRequest : Request
{
    public override Rule GetRules() => Param.Object(new() { ["diagram"] = Param.Integer() });
}
