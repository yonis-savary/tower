using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("parent", "archived_at", "updated_by")]
public sealed class DocPageSummaryResource : ModelResource<DocPage>
{
    public override object ToOutput(DocPage page) => Fields(page);


    internal static Dictionary<string, object?> Fields(DocPage page) =>
        new()
        {
            ["id"] = page.Id,
            ["parent"] = page.Parent,
            ["title"] = page.Title,
            ["tags"] = page.TagList,
            ["version"] = page.Version,
            ["created_by"] = page.CreatedBy,
            ["archived_at"] = page.ArchivedAt,
            // The email of the last author
            ["updated_by"] = page.UpdatedByRelation.IsLoaded ? page.UpdatedByRelation.Value?.Email : null,
            ["updated_at"] = page.UpdatedAt,
        };
}
