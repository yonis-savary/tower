using App.Domain.LiveHandlers;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests;

public sealed class LiveHandlerOrderRequest : Request
{
    public override Rule GetRules() => Param.Object(new()
    {
        ["handlers"] = Param.Array(Param.Integer()).MaxSize(LiveHandlerService.MaxHandlers),
    });

    public IReadOnlyList<long> Order() => [.. ((IEnumerable<object?>)Validated("handlers")!).Select(Convert.ToInt64)];
}
