using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("updated_by")]
public sealed class DiagramResource : ModelResource<Diagram>
{
    public override object ToOutput(Diagram diagram)
    {
        var output = DiagramSummaryResource.Fields(diagram);
        output["content"] = diagram.Content;
        return output;
    }
}
