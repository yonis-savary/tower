using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

// Without its graph: FlowDetailResource gives it
[NullableKeys("last_run")]
public sealed class FlowResource : ModelResource<Flow>
{
    public override object ToOutput(Flow flow) => Fields(flow);


    public static Dictionary<string, object?> Fields(Flow flow)
    {
        var lastRun = FlowRun.Select()
            .Where("flow", flow.Id)
            .Order("id", "DESC")
            .First();

        return new Dictionary<string, object?>
        {
            ["id"] = flow.Id,
            ["name"] = flow.Name,
            ["listen"] = flow.ListenPatterns,
            ["enabled"] = flow.Enabled,
            ["private"] = flow.Private,
            ["user"] = flow.User,
            ["updated_at"] = flow.UpdatedAt,
            ["last_run"] = lastRun is null
                ? null
                : new
                {
                    id = lastRun.Id,
                    status = lastRun.Status,
                    created_at = lastRun.CreatedAt,
                },
        };
    }
}
