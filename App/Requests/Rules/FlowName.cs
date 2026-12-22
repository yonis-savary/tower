using App.Domain.Flows;
using Cube.Web.Http.Rules;

namespace App.Requests.Rules;

public static class FlowName
{
    public static Param Param() =>
        Cube.Web.Http.Rules.Param.String()
            .WithValueCondition(
                name => ((string)name!).Length is > 0 and <= FlowService.MaxNameLength,
                $"{{key}} must contain between 1 and {FlowService.MaxNameLength} characters");
}
