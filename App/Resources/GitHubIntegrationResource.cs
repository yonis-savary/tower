using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

// The GitHub integration, without its token. `account` is the login of the token
[NullableKeys("last_synced_at", "last_error")]
public sealed class GitHubIntegrationResource : ModelResource<Integration>
{
    public override object ToOutput(Integration integration) =>
        new
        {
            owner = integration.Setting("owner") ?? "",
            account = integration.Setting("account") ?? "",
            last_synced_at = integration.LastSyncedAt,
            last_error = integration.LastError,
        };
}
