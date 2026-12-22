using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

// Never its value nor its hash
[NullableKeys("last_used_at", "expires_at")]
public sealed class ApiTokenResource : ModelResource<ApiToken>
{
    public override object ToOutput(ApiToken token) =>
        new
        {
            id = token.Id,
            name = token.Name,
            scope = token.Scope,
            created_at = token.CreatedAt,
            last_used_at = token.LastUsedAt,
            expires_at = token.ExpiresAt,
        };
}
