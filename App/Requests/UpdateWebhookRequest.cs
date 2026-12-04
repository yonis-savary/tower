using Cube.Web.Http.Rules;

namespace App.Requests;

public sealed class UpdateWebhookRequest : WebhookRequest
{
    public override Rule GetRules() => WebhookRules().With(new() { ["enabled"] = Param.Boolean() });
}
