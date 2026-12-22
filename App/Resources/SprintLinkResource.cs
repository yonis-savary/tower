using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("label")]
public sealed class SprintLinkResource : ModelResource<SprintLink>
{
    public override object ToOutput(SprintLink link) =>
        new
        {
            id = link.Id,
            url = link.Url,
            label = link.Label,
        };
}
