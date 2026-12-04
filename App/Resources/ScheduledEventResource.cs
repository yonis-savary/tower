using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("run_at", "last_run_at")]
public sealed class ScheduledEventResource : ModelResource<ScheduledEvent>
{
    public override object ToOutput(ScheduledEvent schedule) => new
    {
        id = schedule.Id,
        name = schedule.Name,
        type = schedule.Type,
        payload = schedule.Payload,
        cron = schedule.Cron,
        run_at = schedule.RunAt,
        enabled = schedule.Enabled,
        created_at = schedule.CreatedAt,
        last_run_at = schedule.LastRunAt,
    };
}
