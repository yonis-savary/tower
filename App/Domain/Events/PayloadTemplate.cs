using System.Text;
using System.Text.RegularExpressions;
using App.Helpers;

namespace App.Domain.Events;

public static partial class PayloadTemplate
{
    // In the order of their first use, with the first default given
    public static IReadOnlyList<PayloadParameter> Parameters(string template)
    {
        var defaults = new OrderedDictionary<string, string?>();
        foreach (var (name, @default) in Placeholders(template))
            defaults[name] = defaults.GetValueOrDefault(name) ?? @default;

        return [.. defaults.Select(parameter => new PayloadParameter(parameter.Key, parameter.Value))];
    }


    // The parameters given two different defaults
    public static IReadOnlyList<string> ConflictingDefaults(string template) =>
    [
        .. Placeholders(template)
            .Where(placeholder => placeholder.Default is not null)
            .GroupBy(placeholder => placeholder.Name)
            .Where(placeholder => placeholder.Select(given => given.Default)
                .Distinct()
                .Count() > 1)
            .Select(placeholder => placeholder.Key)
    ];


    // Every parameter replaced by null: only the structure around them is checked
    public static bool IsObjectTemplate(string template)
    {
        var nulls = Parameters(template).ToDictionary(parameter => parameter.Name, object? (_) => null);
        return Render(template, nulls, int.MaxValue).Refusal is null;
    }


    // A string value is put as is, anything else as JSON. The payload is a JSON object of `maxBytes` at most
    public static (string? Payload, PayloadRefusal? Refusal) Render(
        string template,
        IReadOnlyDictionary<string, object?> values,
        int maxBytes)
    {
        var parameters = Parameters(template);
        var names = parameters.Select(parameter => parameter.Name).ToList();

        var unknown = values.Keys.Except(names).ToList();
        if (unknown.Count > 0)
            return Refused(
                $"Unknown parameters {string.Join(", ", unknown)}, expected {(names.Count == 0 ? "none" : string.Join(", ", names))}");

        var text = parameters.ToDictionary(
            parameter => parameter.Name,
            parameter => values.TryGetValue(parameter.Name, out var value) ? Text(value) : parameter.Default);

        var missing = text.Where(parameter => parameter.Value is null)
            .Select(parameter => parameter.Key)
            .ToList();
        if (missing.Count > 0)
            return Refused($"Missing values for {string.Join(", ", missing)}");

        // Replaced as text: quoted, a value stays a string, bare it is read as JSON
        var payload = Placeholder().Replace(template, match => text[match.Groups[1].Value]!);
        if (!JsonPayload.IsObject(payload))
            return Refused($"The values do not give a JSON object : {payload}");

        var bytes = Encoding.UTF8.GetByteCount(payload);
        if (bytes > maxBytes)
            return Refused($"The values give {bytes} bytes, {maxBytes} at most");

        return (payload, null);
    }


    static (string?, PayloadRefusal?) Refused(string message) => (null, new PayloadRefusal(message));


    static IEnumerable<(string Name, string? Default)> Placeholders(string template) =>
        Placeholder()
            .Matches(template)
            .Select(match => (match.Groups[1].Value, match.Groups[2].Success ? match.Groups[2].Value : null));


    static string Text(object? value) => value as string ?? JsonPayload.Of(value);


    // The default ends at the first }}, on the same line
    [GeneratedRegex(@"\{\{\s*([A-Za-z_][A-Za-z0-9_]*)\s*(?:=\s*(.*?)\s*)?\}\}")]
    private static partial Regex Placeholder();
}
