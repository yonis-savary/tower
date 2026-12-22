using App.Domain.Watch;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Watch;

public sealed class SetTicketStatusRequest : Request
{
    const int MaxLength = 200;


    public override Rule GetRules() =>
        Param.Object(
            new()
            {
                ["text"] = Param.String(nullable: true)
                    .WithValueCondition(
                        text => text is null || ((string)text).Length is > 0 and <= MaxLength,
                        $"{{key}} must contain between 1 and {MaxLength} characters"),
                ["state"] = Param.String(nullable: true)
                    .InArray(WatchService.States)
                    .Optional(),
            });
}
