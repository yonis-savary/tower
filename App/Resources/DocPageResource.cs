using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("parent", "archived_at", "updated_by")]
public sealed class DocPageResource : ModelResource<DocPage>
{
    public override object ToOutput(DocPage page)
    {
        var output = DocPageSummaryResource.Fields(page);
        output["content"] = page.Content;
        return output;
    }
}
