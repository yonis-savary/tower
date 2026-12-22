using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.AccessKeys;

public sealed class PreconfiguredConnectorRequest : Request
{
    public override Rule GetRules() => Param.Object(new() { ["secret"] = Param.String(trim: false) });
}
