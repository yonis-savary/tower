using App.Domain.AccessKeys.Connector;
using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("last_used_at")]
public sealed class AccessKeyResource : ModelResource<AccessKey>
{
    public override object ToOutput(AccessKey key) =>
        new
        {
            id = key.Id,
            name = key.Name,
            client_id = key.ClientId,
            // Patterns of the events sent to the devices using this key
            listen = key.ListenPatterns,
            last_used_at = key.LastUsedAt,
            // The rules written into the downloaded configuration, see HandlerRules
            handlers = HandlerRules.Decode(key.Handlers),
        };
}
