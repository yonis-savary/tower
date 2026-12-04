using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

// Without its source: LiveHandlerDetailResource gives it
[NullableKeys("last_run")]
public sealed class LiveHandlerResource : ModelResource<LiveHandler>
{
    public override object ToOutput(LiveHandler handler) => Fields(handler);

    public static Dictionary<string, object?> Fields(LiveHandler handler)
    {
        var lastRun = LiveHandlerRun.Select()
            .Where("live_handler", handler.Id)
            .Order("id", "DESC")
            .First();

        return new Dictionary<string, object?>
        {
            ["id"] = handler.Id,
            ["name"] = handler.Name,
            ["language"] = handler.Language,
            ["listen"] = handler.ListenPatterns,
            ["enabled"] = handler.Enabled,
            ["position"] = handler.Position,
            ["version"] = handler.Version,
            ["updated_at"] = handler.UpdatedAt,
            ["last_run"] = lastRun is null ? null : new { id = lastRun.Id, status = lastRun.Status, created_at = lastRun.CreatedAt },
        };
    }
}
