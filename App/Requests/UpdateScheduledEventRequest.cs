using Cube.Web.Http.Rules;

namespace App.Requests;

public sealed class UpdateScheduledEventRequest : ScheduledEventRequest
{
    public override Rule GetRules() => Rules().With(new() { ["enabled"] = Param.Boolean() });
}
