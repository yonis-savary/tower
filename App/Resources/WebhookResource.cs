using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("last_called_at")]
public sealed class WebhookResource : ModelResource<Webhook>
{
    public override object ToOutput(Webhook webhook) => new
    {
        id = webhook.Id,
        name = webhook.Name,
        uuid = webhook.Uuid,
        events = webhook.EventTypes,
        enabled = webhook.Enabled,
        // false: no secret, the address alone triggers it
        secured = webhook.Secured,
        created_at = webhook.CreatedAt,
        last_called_at = webhook.LastCalledAt,
    };
}
