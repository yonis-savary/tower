using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace App.Domain.Integrations;

// Reads the answers of a forge or a tracker, where a field can be missing, null, or a number where a string is expected
public static partial class JsonFields
{
    // Null when a key is missing or the value null
    public static JsonElement? At(this JsonElement element, params string[] path)
    {
        foreach (var key in path)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(key, out element))
                return null;
        }

        return element.ValueKind == JsonValueKind.Null ? null : element;
    }


    // A string, or a number as text: the ids of Bitbucket and of Jira's sprints are numbers
    public static string? Text(this JsonElement element, params string[] path) =>
        element.At(path) switch
        {
            { ValueKind: JsonValueKind.String } text => text.GetString(),
            { ValueKind: JsonValueKind.Number } number => number.GetRawText(),
            _ => null,
        };


    public static long? Number(this JsonElement element, params string[] path) =>
        element.At(path) switch
        {
            { ValueKind: JsonValueKind.Number } number when number.TryGetInt64(out var value) => value,
            { ValueKind: JsonValueKind.String } text when long.TryParse(text.GetString(), out var value) => value,
            _ => null,
        };


    public static bool Flag(this JsonElement element, params string[] path) =>
        element.At(path) is { ValueKind: JsonValueKind.True };


    public static bool Has(this JsonElement element, params string[] path) => element.At(path) is not null;


    // Empty when it is not an array
    public static IEnumerable<JsonElement> Items(this JsonElement element, params string[] path) =>
        element.At(path) is { ValueKind: JsonValueKind.Array } items ? items.EnumerateArray() : [];


    // In UTC; Jira writes its offsets without colon (+0100). Null when missing or unreadable
    public static DateTime? Moment(this JsonElement element, params string[] path) =>
        element.Text(path) is { Length: > 0 } text
        && DateTimeOffset.TryParse(
            OffsetWithoutColon().Replace(text, "$1:$2"),
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var moment)
            ? moment.UtcDateTime
            : null;


    [GeneratedRegex(@"([+-]\d{2})(\d{2})$")]
    private static partial Regex OffsetWithoutColon();
}
