using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("hostname", "response", "responded_at", "exit_code")]
public sealed class EventDeliveryResource : ModelResource<EventDelivery>
{
    public override object ToOutput(EventDelivery delivery) =>
        new
        {
            id = delivery.Id,
            connection_uuid = delivery.ConnectionUuid,
            hostname = delivery.Hostname,
            payload = delivery.Payload,
            status = delivery.Status,
            exit_code = delivery.ExitCode,
            response = delivery.Response,
            responded_at = delivery.RespondedAt,
        };
}
