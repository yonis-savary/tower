using App.Requests.Rules;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Diagrams;

// A left out field is kept
public sealed class UpdateDiagramRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["title"] = DiagramFields.Title().Optional(),
                ["content"] = DiagramFields.Content().Optional(),
                ["version"] = Param.Integer().Optional(),
            });
}
