using App.Domain.LiveHandlers;
using App.Helpers;
using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("last_run")]
public sealed class LiveHandlerDetailResource : ModelResource<LiveHandler>
{
    public override object ToOutput(LiveHandler handler)
    {
        var output = LiveHandlerResource.Fields(handler);
        output["source"] = handler.Source;
        output["config"] = JsonPayload.Parse(LiveHandlerService.ConfigOf(handler.Config));
        return output;
    }
}
