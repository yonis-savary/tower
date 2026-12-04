using App.Domain.Events;
using Cube.Routines;

namespace App.Schedules;

public sealed class ScheduledEventSchedule : Schedule
{
    public override void Tasks(Scheduler scheduler) => scheduler.Add("* * * * *", Inject<ScheduledEventService>().TriggerDue);
}
