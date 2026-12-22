using App.Models;

namespace App.Domain.Events.Types.Sources;

public sealed class RecentlyTriggeredTypes : IEventTypeSource
{
    public const int Lines = 200;

    public string Name => "history";


    public async Task<IReadOnlyList<string>> TypesOf(long workspace)
    {
        var lines = await History.Select()
            .Where("workspace", workspace)
            .Where("type", EventService.HistoryType)
            .Where("parent", null)
            .Order("id", "DESC")
            .WithLimit(Lines)
            .FetchAsync();

        return [.. lines.Select(EventService.EventTypeOf).Where(type => type != EventService.HistoryType)];
    }
}
