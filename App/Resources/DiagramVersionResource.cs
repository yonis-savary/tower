using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("author", "token")]
public sealed class DiagramVersionResource : ModelResource<DiagramVersion>
{
    public override object ToOutput(DiagramVersion version)
    {
        var output = DiagramVersionSummaryResource.Fields(version);
        output["content"] = version.Content;
        return output;
    }
}
