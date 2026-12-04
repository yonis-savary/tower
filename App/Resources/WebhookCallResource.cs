using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("ip", "user_agent", "payload")]
public sealed class WebhookCallResource : ModelResource<WebhookCall>
{
    public override object ToOutput(WebhookCall call) => new
    {
        id = call.Id,
        status = call.Status,
        ip = call.Ip,
        user_agent = call.UserAgent,
        payload = call.Payload,
        created_at = call.CreatedAt,
    };
}
