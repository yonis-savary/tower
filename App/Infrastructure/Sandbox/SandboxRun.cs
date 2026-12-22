using System.Text.Json;

namespace App.Infrastructure.Sandbox;

// What the sandbox answered for one run. `Next` are the events the handler sent, as it wrote them
public sealed record SandboxRun(
    string Status,
    long? ExitCode,
    string Output,
    string Errors,
    long? DurationMs,
    IReadOnlyList<JsonElement> Next)
{
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
    public const string Timeout = "timeout";
    public const string Killed = "killed";
    public const string Unavailable = "unavailable";

    public static readonly IReadOnlyList<string> Statuses = [Succeeded, Failed, Timeout, Killed, Unavailable];

    public bool IsSuccess => Status == Succeeded;


    public static SandboxRun NotRun(string reason) => new(Unavailable, null, "", reason, null, []);


    public static SandboxRun FromAnswer(JsonElement answer)
    {
        var status = Text(answer, "status") is { } given && Statuses.Contains(given) ? given : Failed;
        IReadOnlyList<JsonElement> next =
            answer.TryGetProperty("next", out var events) && events.ValueKind == JsonValueKind.Array
                ? [.. events.EnumerateArray().Select(@event => @event.Clone())]
                : [];

        return new SandboxRun(
            status,
            Number(answer, "exit_code"),
            Text(answer, "stdout") ?? "",
            Text(answer, "stderr") ?? "",
            Number(answer, "duration_ms"),
            next);
    }


    static string? Text(JsonElement answer, string key) =>
        answer.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;


    static long? Number(JsonElement answer, string key) =>
        answer.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number
                                                  && value.TryGetInt64(out var number)
            ? number
            : null;
}
