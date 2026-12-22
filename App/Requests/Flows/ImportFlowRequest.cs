using App.Domain.Flows;
using App.Requests.Rules;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Flows;

public sealed class ImportFlowRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["code"] = Param.String()
                    .WithValueCondition(
                        code => ((string)code!).Length <= FlowCode.MaxLength,
                        $"{{key}} must contain {FlowCode.MaxLength} characters at most"),
                ["name"] = FlowName.Param().Optional(),
            });
}
