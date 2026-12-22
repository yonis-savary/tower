using App.Domain.Histories;
using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("parent")]
public sealed class HistoryResource(HistoryService history) : ModelResource<History>
{
    public override object ToOutput(History line) =>
        new
        {
            id = line.Id,
            type = line.Type,
            origin = line.Origin,
            parent = line.Parent,
            children = line.Parent is null ? history.CountChildren(line.Id) : 0,
            details = line.Details,
            created_at = line.CreatedAt,
        };
}
