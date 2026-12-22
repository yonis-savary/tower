using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("flow", "author")]
public sealed class FlowSecretResource : ModelResource<FlowSecret>
{
    public override object ToOutput(FlowSecret secret) =>
        new Dictionary<string, object?>
        {
            ["id"] = secret.Id,
            ["name"] = secret.Name,
            ["flow"] = secret.Flow,
            ["user"] = secret.User,
            ["author"] = User.Find(secret.User)?.Email,
            ["updated_at"] = secret.UpdatedAt,
        };
}
