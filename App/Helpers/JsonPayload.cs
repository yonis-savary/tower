using System.Text.Encodings.Web;
using System.Text.Json;

namespace App.Helpers;

public static class JsonPayload
{
    // As PHP wrote them with JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES: the stored lines stay comparable
    static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };


    public static string Of(object? value) => JsonSerializer.Serialize(value, Options);


    // Kept as an element: decoding into a dictionary would turn an empty object into an empty list on the way out
    public static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();


    public static bool IsObject(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
