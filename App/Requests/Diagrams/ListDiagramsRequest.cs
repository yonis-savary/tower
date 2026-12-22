using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Diagrams;

public sealed class ListDiagramsRequest : Request
{
    public override Rule GetRules() => Param.Object(new() { ["search"] = Param.String().Optional() });
}
