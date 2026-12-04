using App.Domain.LiveHandlers;
using App.Requests.Rules;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests;

// The fields given change, the others are kept
public sealed class UpdateLiveHandlerRequest : Request
{
    public override Rule GetRules() => Param.Object(new()
    {
        ["name"] = LiveHandlerFields.Name().Optional(),
        ["language"] = LiveHandlerFields.Language().Optional(),
        ["source"] = LiveHandlerFields.Source().Optional(),
        ["config"] = LiveHandlerFields.Config().Optional(),
        ["listen"] = LiveHandlerFields.Listen().Optional(),
        ["enabled"] = Param.Boolean().Optional(),
    });

    public LiveHandlerContent Apply(LiveHandlerContent current) => current.With(
        Validated<string?>("name"),
        Validated<string?>("language"),
        Validated<string?>("source"),
        LiveHandlerFields.ConfigOf(Validated("config")),
        ListenRequest.PatternsOf(Validated("listen")));
}
