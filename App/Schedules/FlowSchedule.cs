using App.Domain.Flows;
using App.Infrastructure.Security;
using Cube.Routines;

namespace App.Schedules;

public sealed class FlowSchedule : Schedule
{
    public override void Tasks(Scheduler scheduler)
    {
        scheduler.Add("* * * * *", Inject<FlowRunner>().QueueDueSchedules);
        scheduler.Add("0 0 * * *", Inject<ApiTokenService>().PurgeExpiredFlowTokens);
    }
}
