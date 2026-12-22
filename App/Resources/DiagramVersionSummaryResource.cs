using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("author", "token")]
public sealed class DiagramVersionSummaryResource : ModelResource<DiagramVersion>
{
    public override object ToOutput(DiagramVersion version) => Fields(version);


    internal static Dictionary<string, object?> Fields(DiagramVersion version) =>
        new()
        {
            ["id"] = version.Id,
            ["diagram"] = version.Diagram,
            ["version"] = version.Version,
            ["title"] = version.Title,
            ["author"] = version.UserRelation.IsLoaded ? version.UserRelation.Value?.Email : null,
            ["token"] = version.Token,
            ["created_at"] = version.CreatedAt,
        };
}
