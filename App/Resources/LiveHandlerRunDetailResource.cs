using App.Domain.LiveHandlers;
using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("history", "exit_code", "duration_ms")]
public sealed class LiveHandlerRunDetailResource : ModelResource<LiveHandlerRun>
{
    public override object ToOutput(LiveHandlerRun run)
    {
        var output = LiveHandlerRunResource.Fields(run);
        output["output"] = run.Output ?? "";
        output["errors"] = run.Errors ?? "";
        output["next"] = LiveHandlerRunner.NextOf(run);
        return output;
    }
}
