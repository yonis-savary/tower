using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Events;

public sealed class TriggerQuickActionRequest : Request
{
    public override Rule GetRules() =>
        Param.Object(new() { ["values"] = Param.AnyKeyObject(new AnyParam()).Optional() });


    public IReadOnlyDictionary<string, object?> Values() =>
        Validated<IReadOnlyDictionary<string, object?>>("values") ?? new Dictionary<string, object?>();
}
