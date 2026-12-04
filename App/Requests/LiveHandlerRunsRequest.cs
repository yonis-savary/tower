using App.Sandbox;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests;

public sealed class LiveHandlerRunsRequest : Request
{
    public override Rule GetRules() => Param.Object(new()
    {
        ["before"] = Param.Integer().Optional(),
        ["status"] = Param.String().InArray([.. SandboxRun.Statuses]).Optional(),
    });
}
