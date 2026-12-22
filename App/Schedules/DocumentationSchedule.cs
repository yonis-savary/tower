using App.Domain.Documentation;
using Cube.Routines;

namespace App.Schedules;

public sealed class DocumentationSchedule : Schedule
{
    public override void Tasks(Scheduler scheduler) =>
        scheduler.Add(
            "0 0 * * *",
            Inject<DocumentationService>().PurgeExpiredVersions);
}
