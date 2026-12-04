using App.Domain.AccessKeys;
using App.Domain.AccessKeys.Connector;

namespace App.Domain.Events.Types.Sources;

public sealed class DeviceHandlerTypes(AccessKeyService keys) : IEventTypeSource
{
    public string Name => "device_handler";

    // The `next` events the handlers of the keys answer with, those built from a placeholder excepted
    public async Task<IReadOnlyList<string>> TypesOf(long workspace) =>
        [.. (await keys.ListFor(workspace))
            .SelectMany(keys.HandlersOf)
            .SelectMany(rule => rule.Next)
            .Select(@event => @event.Type)
            .Where(HandlerRules.IsLiteralType)];
}
