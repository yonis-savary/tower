using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("updated_by")]
public sealed class DiagramSummaryResource : ModelResource<Diagram>
{
    public override object ToOutput(Diagram diagram) => Fields(diagram);


    internal static Dictionary<string, object?> Fields(Diagram diagram) =>
        new()
        {
            ["id"] = diagram.Id,
            ["title"] = diagram.Title,
            ["version"] = diagram.Version,
            ["created_by"] = diagram.CreatedBy,
            ["updated_by"] = diagram.UpdatedByRelation.IsLoaded ? diagram.UpdatedByRelation.Value?.Email : null,
            ["updated_at"] = diagram.UpdatedAt,
        };
}
