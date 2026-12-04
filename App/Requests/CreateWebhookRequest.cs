using Cube.Web.Http.Rules;

namespace App.Requests;

public sealed class CreateWebhookRequest : WebhookRequest
{
    // Secured unless told otherwise: it cannot change afterwards
    public override Rule GetRules() => WebhookRules().With(new() { ["secured"] = Param.Boolean().Optional() });
}
