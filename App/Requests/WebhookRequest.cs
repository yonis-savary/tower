using App.Domain.Webhooks;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests;

public class WebhookRequest : Request
{
    public override Rule GetRules() => WebhookRules();

    public static ObjectParam WebhookRules() => Param.Object(new()
    {
        ["name"] = Param.String().WithValueCondition(
            name => ((string)name!).Length is > 0 and <= 100,
            "{key} must contain between 1 and 100 characters"),
        ["events"] = Param.Array(Param.String()).WithValueCondition(
            events => events is IEnumerable<object?> types && IsEventList([.. types]),
            "{key} must list between 1 and 20 event types, lowercase words separated by dots"),
    });

    public IReadOnlyList<string> Events() => [.. Validated<IEnumerable<object?>>("events")!.OfType<string>()];

    static bool IsEventList(IReadOnlyList<object?> types) =>
        types.Count is >= 1 and <= WebhookService.MaxEvents
        && types.All(type => type is string name && name.Length <= WebhookService.MaxEventLength && WebhookService.EventPattern().IsMatch(name));
}
