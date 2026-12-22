using App.Requests.Rules;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Diagrams;

public sealed class CreateDiagramRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["title"] = DiagramFields.Title(),
                ["content"] = DiagramFields.Content().Optional(),
            });
}
