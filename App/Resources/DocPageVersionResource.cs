using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("author", "token")]
public sealed class DocPageVersionResource : ModelResource<DocPageVersion>
{
    public override object ToOutput(DocPageVersion version)
    {
        var output = DocPageVersionSummaryResource.Fields(version);
        output["content"] = version.Content;
        return output;
    }
}
