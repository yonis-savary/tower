using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("user_agent", "last_success_at")]
public sealed class PushSubscriptionResource : ModelResource<PushSubscription>
{
    public override object ToOutput(PushSubscription subscription) =>
        new
        {
            id = subscription.Id,
            // Lets a browser find its own subscription in the list
            endpoint = subscription.Endpoint,
            user_agent = subscription.UserAgent,
            created_at = subscription.CreatedAt,
            last_success_at = subscription.LastSuccessAt,
        };
}
