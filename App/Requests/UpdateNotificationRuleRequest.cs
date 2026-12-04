using Cube.Web.Http.Rules;

namespace App.Requests;

public sealed class UpdateNotificationRuleRequest : NotificationRuleRequest
{
    public override Rule GetRules()
    {
        var rules = Rules();
        rules["enabled"] = Param.Boolean();
        return Param.Object(rules);
    }
}
