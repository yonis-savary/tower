using App.Domain.AccessKeys.Connector;
using Cube.Routines;

namespace App.Schedules;

public sealed class ConfigDownloadSchedule : Schedule
{
    public override void Tasks(Scheduler scheduler) =>
        scheduler.Add(
            "0 0 * * *",
            Inject<ConfigDownloadService>().PurgeExpired);
}
