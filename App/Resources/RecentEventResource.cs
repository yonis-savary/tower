using App.Domain.Histories;
using App.Models;
using Cube.Data.Models;

namespace App.Resources;

// A history line of an event, with how its deliveries went: load its `eventDeliveries`
public sealed class RecentEventResource : ModelResource<History>
{
    public override object ToOutput(History line)
    {
        var statuses = line.EventDeliveries.IsLoaded
            ? line.EventDeliveries.Values.Select(delivery => delivery.Status).ToList()
            : [];

        return new
        {
            id = line.Id,
            type = line.Type,
            origin = line.Origin,
            details = line.Details,
            created_at = line.CreatedAt,
            deliveries = new
            {
                // received: the handler has no answer to give, the device got the event
                succeeded = statuses.Count(status =>
                    status is HistoryService.DeliverySucceeded or HistoryService.DeliveryReceived),
                failed = statuses.Count(status => status is HistoryService.DeliveryFailed),
                waiting = statuses.Count(status =>
                    status is HistoryService.DeliveryPending or HistoryService.DeliveryRunning),
            },
        };
    }
}
