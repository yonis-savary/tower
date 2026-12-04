using App.Domain.Beacons;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests;

public sealed class CreateBeaconRequest : Request
{
    public override Rule GetRules() => Param.Object(new()
    {
        ["name"] = Param.String().WithValueCondition(
            name => ((string)name!).Length is > 0 and <= 100,
            "{key} must contain between 1 and 100 characters"),
        ["hours"] = Param.Integer().WithValueCondition(
            hours => Convert.ToInt64(hours) is >= BeaconService.MinHours and <= BeaconService.MaxHours,
            $"{{key}} must be between {BeaconService.MinHours} and {BeaconService.MaxHours}"),
        ["webhooks"] = Param.Array(WebhookRequest.WebhookRules()).WithValueCondition(
            webhooks => ((IReadOnlyList<object?>)webhooks!).Count is >= 1 and <= BeaconService.MaxWebhooks,
            $"{{key}} must list between 1 and {BeaconService.MaxWebhooks} webhooks"),
        // Left out, the beacon stays closed
        ["receive_workspace"] = ListenRequest.ListenRule().WithValueCondition(
            listen => ((IReadOnlyList<object?>)listen!).Count > 0,
            "{key} must list at least one event pattern, or be left out to keep the beacon closed").Optional(),
        ["emit_to_workspace"] = Param.Boolean().Optional(),
    });

    public IReadOnlyList<BeaconWebhookDefinition> Webhooks() =>
        [.. Validated<IEnumerable<object?>>("webhooks")!.Cast<IReadOnlyDictionary<string, object?>>().Select(webhook => new BeaconWebhookDefinition(
            (string)webhook["name"]!,
            [.. ((IEnumerable<object?>)webhook["events"]!).OfType<string>()]))];

    public IReadOnlyList<string>? ReceiveWorkspace() => ListenRequest.PatternsOf(Validated<object?>("receive_workspace"));
}
