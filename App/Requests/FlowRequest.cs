using System.Text;
using App.Domain.Flows;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests;

// `graph` is the JSON document of the editor; FlowGraphCheck tells what it must hold
public sealed class FlowRequest : Request
{
    public override Rule GetRules() => Param.Object(new()
    {
        ["name"] = Param.String().WithValueCondition(
            name => ((string)name!).Length is > 0 and <= 100,
            "{key} must contain between 1 and 100 characters"),
        ["graph"] = Param.String().WithValueCondition(
            graph => Encoding.UTF8.GetByteCount((string)graph!) <= FlowService.MaxGraphBytes,
            $"{{key}} must be {FlowService.MaxGraphBytes} bytes at most"),
        ["enabled"] = Param.Boolean().Optional(),
        ["private"] = Param.Boolean().Optional(),
    });
}
