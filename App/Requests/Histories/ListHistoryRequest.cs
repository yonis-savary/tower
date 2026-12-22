using Cube.Web.Http.Rules;

namespace App.Requests.Histories;

public sealed class ListHistoryRequest : HistoryRequest
{
    public override Rule GetRules() => Rules().With(new() { ["parent"] = Param.Integer().Optional() });
}
