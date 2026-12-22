using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Notifications;

public sealed class PushClaimRequest : Request
{
    public override Rule GetRules() => Param.Object(new() { ["endpoint"] = PushSubscriptionRequest.EndpointRule() });
}
