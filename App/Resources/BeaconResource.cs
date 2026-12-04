using App.Domain.Beacons;
using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("expired_at", "receive_workspace", "webhooks.*.last_called_at")]
public sealed class BeaconResource(BeaconService beacons, BeaconWebhookResource webhooks) : ModelResource<Beacon>
{
    public override object ToOutput(Beacon beacon) => new
    {
        id = beacon.Id,
        name = beacon.Name,
        active = !beacon.IsExpired,
        // The line to give as `parent` to the history to read the events of the beacon
        history = beacon.History,
        events = beacons.CountEvents(beacon),
        webhooks = webhooks.Of((beacon.Webhooks.IsLoaded ? beacon.Webhooks.Values : beacon.Webhooks.Load()).OrderBy(webhook => webhook.Id)),
        receive_workspace = beacon.ReceiveWorkspace is null ? null : beacon.ReceiveWorkspacePatterns,
        emit_to_workspace = beacon.EmitToWorkspace,
        created_at = beacon.CreatedAt,
        expires_at = beacon.ExpiresAt,
        expired_at = beacon.ExpiredAt,
    };
}
