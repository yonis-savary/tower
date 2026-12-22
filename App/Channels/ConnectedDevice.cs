using System.Text.Json.Serialization;

namespace App.Channels;

public sealed record ConnectedDevice(
    [property: JsonPropertyName("uuid")] string Uuid,
    [property: JsonPropertyName("hostname")]
    string? Hostname,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("user_agent")]
    string? UserAgent,
    [property: JsonPropertyName("access_key")]
    string AccessKey,
    [property: JsonPropertyName("connected_at")]
    string ConnectedAt)
{
    public IReadOnlyDictionary<string, object?> ToDetails() =>
        new Dictionary<string, object?>
        {
            ["uuid"] = Uuid,
            ["hostname"] = Hostname,
            ["type"] = Type,
            ["user_agent"] = UserAgent,
            ["access_key"] = AccessKey,
            ["connected_at"] = ConnectedAt,
        };
}
