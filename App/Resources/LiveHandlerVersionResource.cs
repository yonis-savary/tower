using App.Models;
using Cube.Data.Models;

namespace App.Resources;

// Without its source: LiveHandlerVersionDetailResource gives it
public sealed class LiveHandlerVersionResource : ModelResource<LiveHandlerVersion>
{
    public override object ToOutput(LiveHandlerVersion version) => Fields(version);

    public static Dictionary<string, object?> Fields(LiveHandlerVersion version) => new()
    {
        ["version"] = version.Version,
        ["name"] = version.Name,
        ["language"] = version.Language,
        ["listen"] = version.ListenPatterns,
        // `mcp` for a version written by an agent
        ["origin"] = version.Origin,
        ["created_at"] = version.CreatedAt,
    };
}
