using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("last_called_at")]
public sealed class BeaconWebhookResource : ModelResource<Webhook>
{
    public override object ToOutput(Webhook webhook) => new
    {
        id = webhook.Id,
        name = webhook.Name,
        path = $"/api/hooks/{webhook.Uuid}",
        events = webhook.EventTypes,
        last_called_at = webhook.LastCalledAt,
    };
}
