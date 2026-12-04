using App.Models;

namespace App.Domain.LiveHandlers;

public sealed class LiveHandlerService
{
    // `user` keeps the handlers of the other members
    public async Task DeleteAllOf(long workspace, long? user = null)
    {
        var handlers = await LiveHandler.Select()
            .Where("workspace", workspace)
            .When(user is not null, query => query.Where("user", user))
            .FetchAsync();

        foreach (var handler in handlers)
            await DeleteRows(handler.Id);
    }

    static async Task DeleteRows(long handler)
    {
        await LiveHandlerRun.Delete().Where("live_handler", handler).ExecuteAsync();
        await LiveHandlerVersion.Delete().Where("live_handler", handler).ExecuteAsync();
        await ApiToken.Delete().Where("live_handler", handler).ExecuteAsync();
        await LiveHandler.Delete().Where("id", handler).ExecuteAsync();
    }
}
