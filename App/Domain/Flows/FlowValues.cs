using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using App.Helpers;

namespace App.Domain.Flows;

public static class FlowValues
{
    public static string Text(JsonNode? value) =>
        value switch
        {
            null => "",
            JsonValue scalar when scalar.GetValueKind() == JsonValueKind.String => scalar.GetValue<string>(),
            JsonValue scalar => scalar.ToJsonString(),
            _ => JsonPayload.Of(value),
        };


    // Truthy as in JavaScript: false, 0, "", "false", null and empty lists or objects are false
    public static bool Boolean(JsonNode? value) =>
        value switch
        {
            null => false,
            JsonArray list => list.Count > 0,
            JsonObject values => values.Count > 0,
            _ => value.GetValueKind() switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False or JsonValueKind.Null => false,
                JsonValueKind.Number => NumberOf(value.AsValue()) != 0,
                _ => value.GetValue<string>() is { Length: > 0 } text
                     && !text.Equals("false", StringComparison.OrdinalIgnoreCase) && text != "0",
            },
        };


    public static double? Number(JsonNode? value) =>
        value switch
        {
            JsonValue scalar when scalar.GetValueKind() == JsonValueKind.Number => NumberOf(scalar),
            JsonValue scalar when scalar.GetValueKind() == JsonValueKind.String
                                  && double.TryParse(
                                      scalar.GetValue<string>(),
                                      NumberStyles.Float,
                                      CultureInfo.InvariantCulture,
                                      out var parsed) => parsed,
            _ => null,
        };


    // A value built in C# holds its own type (int, long...), which GetValue<double>() refuses
    static double NumberOf(JsonValue scalar) => double.Parse(scalar.ToJsonString(), CultureInfo.InvariantCulture);


    // As JSON, so that a debug line tells "" from null and "1" from 1
    public static string Shown(JsonNode? value) => JsonPayload.Of(value);


    public static JsonElement Element(JsonNode? value) => JsonSerializer.SerializeToElement(value);
}
