using App.Domain.AccessKeys.Connector;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.AccessKeys;

public sealed class CreateAccessKeyRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["name"] = Param.String()
                    .WithValueCondition(
                        name => ((string)name!).Length is > 0 and <= 100,
                        "{key} must contain between 1 and 100 characters"),
                // Every event when left out
                ["listen"] = ListenRequest.ListenRule().Optional(),
                ["handlers"] = HandlerRules.Rule().Optional(),
            });
}
