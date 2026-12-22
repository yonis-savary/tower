using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("author")]
public sealed class TaskHistoryResource : ModelResource<History>
{
    public override object ToOutput(History line) =>
        new
        {
            id = line.Id,
            type = line.Type,
            details = line.Details,
            author = line.UserRelation.IsLoaded ? line.UserRelation.Value?.Email : null,
            created_at = line.CreatedAt,
        };
}
