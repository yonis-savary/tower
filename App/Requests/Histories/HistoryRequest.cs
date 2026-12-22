using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Histories;

public class HistoryRequest : Request
{
    public override Rule GetRules() => Rules();


    protected static ObjectParam Rules() => Param.Object(new() { ["before"] = Param.Integer().Optional() });
}
