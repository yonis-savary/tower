using App.Domain.AccessKeys.Connector;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.AccessKeys;

public sealed class UpdateHandlersRequest : Request
{
    public override Rule GetRules() => Param.Object(new() { ["handlers"] = HandlerRules.Rule() });
}
