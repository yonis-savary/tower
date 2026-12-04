using App.Domain.Beacons;
using Cube.Routines;

namespace App.Schedules;

public sealed class BeaconSchedule : Schedule
{
    public override void Tasks(Scheduler scheduler) => scheduler
        .Add("* * * * *", Inject<BeaconService>().ExpireDue)
        .Add("0 0 * * *", Inject<BeaconService>().PurgeExpired);
}
