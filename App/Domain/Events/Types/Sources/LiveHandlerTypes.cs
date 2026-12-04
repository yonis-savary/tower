using App.Domain.LiveHandlers;
using App.Models;

namespace App.Domain.Events.Types.Sources;

public sealed class LiveHandlerTypes : IEventTypeSource
{
    public string Name => "live_handler";

    // The literal `next` events of the HandlerJSON handlers: what a Python one sends is only known when it runs
    public async Task<IReadOnlyList<string>> TypesOf(long workspace)
    {
        var jsonHandlers = await LiveHandler.Select()
            .Where("workspace", workspace)
            .Where("language", LiveHandlerService.LanguageJson)
            .FetchAsync();

        return [.. jsonHandlers.SelectMany(handler => HandlerJson.NextTypesOf(handler.Source))];
    }
}
