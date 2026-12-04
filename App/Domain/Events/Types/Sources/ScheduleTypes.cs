using App.Models;

namespace App.Domain.Events.Types.Sources;

public sealed class ScheduleTypes : IEventTypeSource
{
    public string Name => "schedule";

    public async Task<IReadOnlyList<string>> TypesOf(long workspace) =>
        [.. (await ScheduledEvent.Select().Where("workspace", workspace).FetchAsync()).Select(schedule => schedule.Type)];
}
