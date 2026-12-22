using App.Helpers;
using App.Requests.Events;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Flows;

public sealed class RunFlowRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["type"] = TriggerEventRequest.TypeRule(),
                ["payload"] = TriggerEventRequest.ObjectPayloadRule().Optional(),
                ["node"] = Param.String(nullable: true).Optional(),
            });


    public string Payload() => JsonPayload.Of(Validated("payload") ?? new Dictionary<string, object?>());
}
