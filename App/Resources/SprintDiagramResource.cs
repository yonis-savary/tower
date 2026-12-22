using App.Models;
using Cube.Data.Models;

namespace App.Resources;

public sealed class SprintDiagramResource : ModelResource<SprintDiagram>
{
    public override object ToOutput(SprintDiagram link) =>
        new
        {
            id = link.Id,
            diagram = link.Diagram,
            title = link.DiagramRelation.Value!.Title,
        };
}
