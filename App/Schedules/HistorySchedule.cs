using App.Domain.Histories;
using Cube.Routines;

namespace App.Schedules;

public sealed class HistorySchedule : Schedule
{
    public override void Tasks(Scheduler scheduler) =>
        scheduler.Add("0 0 * * *", Inject<HistoryService>().PurgeExpired);
}
