using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

// Its output and errors cut: LiveHandlerRunDetailResource gives them whole
[NullableKeys("history", "exit_code", "duration_ms")]
public sealed class LiveHandlerRunResource : ModelResource<LiveHandlerRun>
{
    const int PreviewLength = 300;

    public override object ToOutput(LiveHandlerRun run) => Fields(run);

    public static Dictionary<string, object?> Fields(LiveHandlerRun run) => new()
    {
        ["id"] = run.Id,
        ["version"] = run.Version,
        ["history"] = run.History,
        ["event"] = run.Event,
        ["manual"] = run.Manual,
        ["status"] = run.Status,
        ["exit_code"] = run.ExitCode,
        ["duration_ms"] = run.DurationMs,
        ["output_preview"] = Preview(run.Output),
        ["errors_preview"] = Preview(run.Errors),
        ["created_at"] = run.CreatedAt,
    };

    static string Preview(string? text)
    {
        text ??= "";
        if (text.Length <= PreviewLength)
            return text;

        // Never ending on half a surrogate pair
        var length = char.IsHighSurrogate(text[PreviewLength - 1]) ? PreviewLength - 1 : PreviewLength;
        return text[..length];
    }
}
