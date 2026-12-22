using System.Text.Json;
using Cube.Env;

namespace App.Domain.Release;

public sealed record DegradedState(string Since, string Failing);

public sealed class DegradedMode
{
    // Written by Docker/release.sh when it brings the previous release back, removed by the next make deploy
    public const string File = "release-degraded.json";


    public DegradedState? Current(Storage? storage = null)
    {
        storage ??= Storage.Instance;
        if (!storage.IsFile(File))
            return null;

        var state = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(storage.Read(File)) ?? [];
        return new DegradedState(Read(state, "since"), Read(state, "failing"));
    }


    static string Read(Dictionary<string, JsonElement> state, string key) =>
        state.GetValueOrDefault(key) switch
        {
            { ValueKind: JsonValueKind.Undefined or JsonValueKind.Null } => "",
            { ValueKind: JsonValueKind.String } value => value.GetString()!,
            var value => value.GetRawText(),
        };
}
