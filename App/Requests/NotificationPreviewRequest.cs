using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests;

// The text a rule would give for an example event
public sealed class NotificationPreviewRequest : Request
{
    public override Rule GetRules()
    {
        var rules = TriggerEventRequest.EventRules();
        rules["title"] = NotificationRuleRequest.TextRule();
        rules["body"] = NotificationRuleRequest.TextRule();
        return Param.Object(rules);
    }
}
