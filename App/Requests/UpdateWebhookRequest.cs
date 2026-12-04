using Cube.Web.Http.Rules;

namespace App.Requests;

public sealed class UpdateWebhookRequest : WebhookRequest
{
    public override Rule GetRules() => Rules().With(new() { ["enabled"] = Param.Boolean() });
}
