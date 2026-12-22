using App.Models;

namespace App.Domain.Events.Types.Sources;

public sealed class QuickActionTypes : IEventTypeSource
{
    public string Name => "quick_action";


    public async Task<IReadOnlyList<string>> TypesOf(long workspace) =>
    [
        .. (await QuickAction.Select()
            .Where("workspace", workspace)
            .FetchAsync()).Select(action => action.Type)
    ];
}
