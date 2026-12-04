using System.Text.Json;
using App.Helpers;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests;

public sealed class RunLiveHandlerRequest : Request
{
    public override Rule GetRules() => Param.Object(new()
    {
        ["type"] = TriggerEventRequest.TypeRule(),
        ["payload"] = TriggerEventRequest.ObjectPayloadRule().Optional(),
    });

    public JsonElement Payload() => JsonPayload.Parse(JsonPayload.Of(Validated("payload") ?? new Dictionary<string, object?>()));
}
