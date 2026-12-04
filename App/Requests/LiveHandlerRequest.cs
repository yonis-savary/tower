using App.Domain.LiveHandlers;
using App.Requests.Rules;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests;

public sealed class LiveHandlerRequest : Request
{
    public override Rule GetRules() => Param.Object(new()
    {
        ["name"] = LiveHandlerFields.Name(),
        ["language"] = LiveHandlerFields.Language(),
        ["source"] = LiveHandlerFields.Source(),
        ["config"] = LiveHandlerFields.Config().Optional(),
        ["listen"] = LiveHandlerFields.Listen(),
        ["enabled"] = Param.Boolean().Optional(),
    });

    public LiveHandlerContent Content() => new(
        Validated<string>("name")!,
        Validated<string>("language")!,
        Validated<string>("source")!,
        LiveHandlerFields.ConfigOf(Validated("config")) ?? "{}",
        ListenRequest.PatternsOf(Validated("listen"))!);
}
