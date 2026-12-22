using App.Models;
using Cube.Data.Models;

namespace App.Resources;

public sealed class SprintDocPageResource : ModelResource<SprintDocPage>
{
    public override object ToOutput(SprintDocPage link) =>
        new
        {
            id = link.Id,
            page = link.Page,
            title = link.PageRelation.Value!.Title,
        };
}
