using App.Models;
using Cube.Data.Models;

namespace App.Resources;

public sealed class RefusedWebhookCallResource : ModelResource<WebhookCall>
{
    public override object ToOutput(WebhookCall call) => new
    {
        id = call.Id,
        webhook = call.Webhook,
        // Empty in the OpenAPI example, made without relations
        webhook_name = call.WebhookRelation.IsLoaded ? call.WebhookRelation.Value!.Name : "",
        status = call.Status,
        created_at = call.CreatedAt,
    };
}
