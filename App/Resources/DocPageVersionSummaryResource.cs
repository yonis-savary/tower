using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("author", "token")]
public sealed class DocPageVersionSummaryResource : ModelResource<DocPageVersion>
{
    public override object ToOutput(DocPageVersion version) => Fields(version);


    internal static Dictionary<string, object?> Fields(DocPageVersion version) =>
        new()
        {
            ["id"] = version.Id,
            ["page"] = version.Page,
            ["version"] = version.Version,
            ["title"] = version.Title,
            ["tags"] = version.TagList,
            ["author"] = version.UserRelation.IsLoaded ? version.UserRelation.Value?.Email : null,
            // The agent token the version was written through
            ["token"] = version.Token,
            ["created_at"] = version.CreatedAt,
        };
}
