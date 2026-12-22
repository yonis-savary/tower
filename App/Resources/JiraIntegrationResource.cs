using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

// The Jira integration, without its token
[NullableKeys("last_synced_at", "last_error")]
public sealed class JiraIntegrationResource : ModelResource<Integration>
{
    public override object ToOutput(Integration integration) =>
        new
        {
            site = integration.Setting("site") ?? "",
            email = integration.Setting("email") ?? "",
            last_synced_at = integration.LastSyncedAt,
            last_error = integration.LastError,
        };
}
