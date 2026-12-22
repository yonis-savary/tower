using App.Helpers;
using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

// `steps` lists the nodes the run went through, in order: {node, type, next, message, error, duration_ms, debug}, `debug` being the line a node in debug describes itself with
[NullableKeys("history")]
public sealed class FlowRunResource : ModelResource<FlowRun>
{
    public override object ToOutput(FlowRun run) =>
        new
        {
            id = run.Id,
            history = run.History,
            @event = run.Event,
            manual = run.Manual,
            status = run.Status,
            steps = JsonPayload.Parse(run.Steps),
            duration_ms = run.DurationMs,
            created_at = run.CreatedAt,
        };
}
