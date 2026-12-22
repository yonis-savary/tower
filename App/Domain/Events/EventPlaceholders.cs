using System.Text.Json;
using System.Text.RegularExpressions;
using App.Helpers;

namespace App.Domain.Events;

// The placeholders of the connector handlers, shared by every template written against an event: `{event}`,
// `{workspace}` and dotted paths of the payload (`{payload.author.name}`). A placeholder without a value stays as written.
// Flows also take `{payload.branch:main}`, the default of a missing or null field: the connector does not know it yet
public static partial class EventPlaceholders
{
    public static string Render(string template, IReadOnlyDictionary<string, string> values, JsonElement payload) =>
        Placeholder()
            .Replace(
                template,
                match => ValueOf(match.Groups["name"].Value, values, payload) ?? DefaultOf(match) ?? match.Value);


    // The value at a dotted path of the payload (`author.name`), an object or a list written as JSON
    public static string? ValueAt(JsonElement payload, string path)
    {
        if (ElementAt(payload, path) is not { } current)
            return null;

        return current.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.String => current.GetString(),
            JsonValueKind.Object or JsonValueKind.Array => JsonPayload.Of(current),
            _ => current.GetRawText(),
        };
    }


    public static JsonElement? ElementAt(JsonElement payload, string path)
    {
        var current = payload;
        foreach (var key in path.Split('.'))
        {
            if (current.ValueKind == JsonValueKind.Object && current.TryGetProperty(key, out var child))
                current = child;
            else if (current.ValueKind == JsonValueKind.Array && int.TryParse(key, out var index) && index >= 0
                     && index < current.GetArrayLength())
                current = current[index];
            else
                return null;
        }

        return current;
    }


    static string? ValueOf(string name, IReadOnlyDictionary<string, string> values, JsonElement payload) =>
        values.TryGetValue(name, out var value) ? value
        : name.StartsWith("payload.", StringComparison.Ordinal) ? ValueAt(payload, name["payload.".Length..])
        : null;


    // Only a payload field takes its default, so that `{value:.2f}` in a Python f-string stays as written
    static string? DefaultOf(Match match) =>
        match.Groups["default"].Success && match.Groups["name"].Value.StartsWith("payload.", StringComparison.Ordinal)
            ? match.Groups["default"].Value
            : null;


    // A name of letters, digits, dots and underscores, then an optional `:default` holding no brace
    [GeneratedRegex(@"\{(?<name>[A-Za-z0-9_.]+)(?::(?<default>[^{}]*))?\}")]
    private static partial Regex Placeholder();
}
