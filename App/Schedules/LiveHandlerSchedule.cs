using App.Domain.LiveHandlers;
using App.Security;
using Cube.Routines;

namespace App.Schedules;

public sealed class LiveHandlerSchedule : Schedule
{
    public override void Tasks(Scheduler scheduler)
    {
        scheduler.Add("0 0 * * *", Inject<LiveHandlerService>().PurgeExpiredRuns);
        scheduler.Add("0 0 * * *", Inject<ApiTokenService>().PurgeExpiredLiveHandlerTokens);
    }
}
