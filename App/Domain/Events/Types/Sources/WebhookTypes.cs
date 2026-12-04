using App.Domain.Webhooks;

namespace App.Domain.Events.Types.Sources;

public sealed class WebhookTypes(WebhookService webhooks) : IEventTypeSource
{
    public string Name => "webhook";

    public async Task<IReadOnlyList<string>> TypesOf(long workspace) =>
        [.. (await webhooks.ListFor(workspace)).SelectMany(webhook => webhook.EventTypes)];
}
