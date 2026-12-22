using App.Domain.Agenda;
using Cube.Routines;

namespace App.Schedules;

public sealed class AgendaSchedule : Schedule
{
    public override void Tasks(Scheduler scheduler) =>
        scheduler.Add("* * * * *", Inject<AgendaService>().AnnounceUpcoming);
}
