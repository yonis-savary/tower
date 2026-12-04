using App.Domain.LiveHandlers;
using App.Helpers;
using App.Models;
using Cube.Data.Models;

namespace App.Resources;

public sealed class LiveHandlerVersionDetailResource : ModelResource<LiveHandlerVersion>
{
    public override object ToOutput(LiveHandlerVersion version)
    {
        var output = LiveHandlerVersionResource.Fields(version);
        output["source"] = version.Source;
        output["config"] = JsonPayload.Parse(LiveHandlerService.ConfigOf(version.Config));
        return output;
    }
}
