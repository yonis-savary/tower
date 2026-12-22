using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Flows;

// Without `value`, the secret keeps its value: it is never read back to be sent again
public sealed class UpdateFlowSecretRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["name"] = FlowSecretRequest.NameRule(),
                ["value"] = FlowSecretRequest.ValueRule().Optional(),
            });
}
