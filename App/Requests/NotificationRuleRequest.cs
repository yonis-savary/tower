using App.Domain.Notifications;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests;

public class NotificationRuleRequest : Request
{
    public override Rule GetRules() => Param.Object(Rules());

    protected static Dictionary<string, Rule> Rules() => new()
    {
        ["name"] = Param.String().WithValueCondition(name => ((string)name!).Length is > 0 and <= 100, "{key} must contain between 1 and 100 characters"),
        ["listen"] = ListenRequest.ListenRule().WithValueCondition(listen => ((IReadOnlyList<object?>)listen!).Count > 0, "{key} must list at least one event pattern"),
        ["title"] = TextRule(),
        ["body"] = TextRule(),
    };

    // A template with placeholders such as {payload.title}. Null, missing or empty: the default text
    public static Param TextRule() => Param.String(nullable: true).WithValueCondition(
        template => ((string)template!).Length <= PushService.MaxTemplateLength,
        $"{{key}} must contain {PushService.MaxTemplateLength} characters at most").Optional();

    public IReadOnlyList<string> Listen() => ListenRequest.PatternsOf(Validated("listen"))!;
}
