using App.Domain.Diagrams;
using Cube.Routines;

namespace App.Schedules;

public sealed class DiagramSchedule : Schedule
{
    public override void Tasks(Scheduler scheduler) =>
        scheduler.Add(
            "0 0 * * *",
            Inject<DiagramService>().PurgeExpiredVersions);
}
