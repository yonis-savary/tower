using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using App.Domain.Events;
using App.Helpers;
using Cube.Web.Http.Rules;

namespace App.Domain.AccessKeys.Connector;

public sealed record HandlerPair(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("value")] string Value);

// `text` for a text answer, `fields` for an object answer
public sealed record HandlerResponse(
    [property: JsonPropertyName("mode")] string Mode,
    [property: JsonPropertyName("text"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Text = null,
    [property: JsonPropertyName("fields"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<HandlerPair>? Fields = null);

public sealed record HandlerNextEvent(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("payload")]
    IReadOnlyList<HandlerPair> Payload);

public sealed record HandlerRule(
    [property: JsonPropertyName("pattern")]
    string Pattern,
    [property: JsonPropertyName("run")] IReadOnlyList<string> Run,
    [property: JsonPropertyName("response")]
    HandlerResponse? Response,
    [property: JsonPropertyName("next")] IReadOnlyList<HandlerNextEvent> Next);

// The handler rules of a configuration, as the front edits them: a list, so that their order and their patterns
// survive JSON. Written into the downloaded configuration in the format of the connector (see ToConnector()), and
// validated with the same constraints as its `parse_chain`, so that the connector never refuses them
public static partial class HandlerRules
{
    public const int MaxRules = 50;
    public const int MaxCommands = 10;
    public const int MaxCommandLength = 1000;
    public const int MaxTextLength = 4000;
    public const int MaxPairs = 20;
    public const int MaxKeyLength = 100;
    public const int MaxValueLength = 1000;


    // `{payload.title}`: replaced by the connector
    [GeneratedRegex(@"\{[A-Za-z0-9_.]+\}")]
    private static partial Regex Placeholder();


    [GeneratedRegex(@"^[a-z0-9_-]+(\.[a-z0-9_-]+)*$")]
    private static partial Regex EventType();


    public static ArrayParam Rule() =>
        Param.Array(
                Param.Object(
                    new()
                    {
                        ["pattern"] = Param.String()
                            .WithValueCondition(
                                pattern => AccessKeyService.ListenPattern().IsMatch((string)pattern!),
                                "{key} must be an event pattern of lowercase letters, digits, dots, dashes, underscores, * and ?"),
                        ["run"] = Param.Array(Command())
                            .WithValueCondition(
                                run => ((IReadOnlyList<object?>)run!).Count is >= 1 and <= MaxCommands,
                                $"{{key}} must list between 1 and {MaxCommands} commands"),
                        ["response"] = Param.Object(
                                new()
                                {
                                    ["mode"] = Param.String().InArray(["text", "fields"]),
                                    ["text"] = Param.String(trim: false)
                                        .WithValueCondition(
                                            text => ((string)text!).Length <= MaxTextLength,
                                            $"{{key}} must contain {MaxTextLength} characters at most")
                                        .Optional(),
                                    ["fields"] = Pairs().Optional(),
                                },
                                nullable: true)
                            .WithValueCondition(
                                response => IsAnswer((IReadOnlyDictionary<string, object?>)response!),
                                "{key} must give a text, or at least one field")
                            .Optional(),
                        ["next"] = Param.Array(
                                Param.Object(
                                    new()
                                    {
                                        ["type"] = Param.String()
                                            .WithValueCondition(
                                                type => IsEventType((string)type!),
                                                "{key} must be lowercase words separated by dots, 100 characters at most"),
                                        ["payload"] = Pairs().Optional(),
                                    }))
                            .WithValueCondition(
                                next => ((IReadOnlyList<object?>)next!).Count <= EventService.MaxNextEvents,
                                $"{{key}} lists {EventService.MaxNextEvents} events at most")
                            .Optional(),
                    }))
            .WithValueCondition(
                rules => HasDistinct((IReadOnlyList<object?>)rules!, "pattern", MaxRules),
                $"{{key}} must list {MaxRules} rules at most, each with its own pattern");


    // A type with placeholders (`{event}.done`) is checked as the connector would send it, with a word in place of
    // each placeholder
    public static bool IsEventType(string type) =>
        type.Length <= 100 && EventType().IsMatch(Placeholder().Replace(type, "x"));


    // A type built from a placeholder is only known once the event arrives
    public static bool IsLiteralType(string type) => !Placeholder().IsMatch(type);


    // From the rules validated by Rule(): every key present, in a stable order
    public static IReadOnlyList<HandlerRule> Normalize(object? validated) =>
    [
        .. ((IEnumerable<object?>?)validated ?? []).Cast<IReadOnlyDictionary<string, object?>>()
        .Select(rule => new HandlerRule(
            (string)rule["pattern"]!,
            [.. ((IEnumerable<object?>)rule["run"]!).Cast<string>()],
            rule.GetValueOrDefault("response") is IReadOnlyDictionary<string, object?> response
                ? (string)response["mode"]! == "text"
                    ? new HandlerResponse("text", Text: (string)response["text"]!)
                    : new HandlerResponse("fields", Fields: PairsOf(response["fields"]))
                : null,
            [
                .. ((IEnumerable<object?>?)rule.GetValueOrDefault("next") ?? [])
                .Cast<IReadOnlyDictionary<string, object?>>()
                .Select(@event => new HandlerNextEvent(
                    (string)@event["type"]!,
                    PairsOf(@event.GetValueOrDefault("payload"))))
            ]))
    ];


    // The `handlers` section of the connector, null without rules: the connector refuses an empty one
    public static JsonObject? ToConnector(IReadOnlyList<HandlerRule> rules)
    {
        if (rules.Count == 0)
            return null;

        var handlers = new JsonObject();
        foreach (var rule in rules)
        {
            var handler = new JsonObject
            {
                ["run"] = rule.Run.Count == 1
                    ? JsonValue.Create(rule.Run[0])
                    : new JsonArray([.. rule.Run.Select(command => (JsonNode?)JsonValue.Create(command))]),
            };

            // Without a response, the connector answers with the output of the commands
            if (rule.Response is { } response)
                handler["response"] = response.Mode == "text"
                    ? JsonValue.Create(response.Text)
                    : ToObject(response.Fields ?? []);

            if (rule.Next.Count > 0)
                handler["next"] = new JsonArray(
                [
                    .. rule.Next.Select(@event => (JsonNode?)new JsonObject
                    {
                        ["type"] = @event.Type,
                        ["payload"] = ToObject(@event.Payload),
                    })
                ]);

            handlers[rule.Pattern] = handler;
        }

        return handlers;
    }


    public static IReadOnlyList<HandlerRule> Decode(string? stored)
    {
        if (string.IsNullOrEmpty(stored))
            return [];

        try
        {
            return JsonSerializer.Deserialize<List<HandlerRule>>(stored) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }


    public static string Encode(IReadOnlyList<HandlerRule> rules) => JsonPayload.Of(rules);


    // Whether Python's `shlex.split()` accepts the command: the connector refuses a configuration whose quotes are
    // left open, or that ends with a lone backslash
    public static bool IsSplittable(string command)
    {
        char? quote = null;

        for (var i = 0; i < command.Length; i++)
        {
            var character = command[i];

            if (quote == '\'')
            {
                quote = character == '\'' ? null : quote;
                continue;
            }

            if (character == '\\')
            {
                if (++i >= command.Length)
                    return false;
                continue;
            }

            if (character == '"' || (character == '\'' && quote is null))
                quote = quote == character ? null : quote ?? character;
        }

        return quote is null;
    }


    static Param Command() =>
        Param.String()
            .WithValueCondition(
                command => ((string)command!).Length is >= 1 and <= MaxCommandLength && IsSplittable((string)command!),
                $"{{key}} must contain between 1 and {MaxCommandLength} characters, with every quote closed");


    static ArrayParam Pairs() =>
        Param.Array(
                Param.Object(
                    new()
                    {
                        ["key"] = Param.String()
                            .WithValueCondition(
                                key => ((string)key!).Length is >= 1 and <= MaxKeyLength,
                                $"{{key}} must contain between 1 and {MaxKeyLength} characters"),
                        ["value"] = Param.String(trim: false)
                            .WithValueCondition(
                                value => ((string)value!).Length <= MaxValueLength,
                                $"{{key}} must contain {MaxValueLength} characters at most"),
                    }))
            .WithValueCondition(
                pairs => HasDistinct((IReadOnlyList<object?>)pairs!, "key", MaxPairs),
                $"{{key}} must list {MaxPairs} fields at most, each with its own name");


    static bool IsAnswer(IReadOnlyDictionary<string, object?> response) =>
        response.GetValueOrDefault("mode") switch
        {
            "text" => response.GetValueOrDefault("text") is string text && text.Trim() != "",
            "fields" => response.GetValueOrDefault("fields") is IReadOnlyList<object?> { Count: > 0 },
            _ => false,
        };


    static bool HasDistinct(IReadOnlyList<object?> items, string key, int max) =>
        items.Count <= max
        && items.Select(item => (item as IReadOnlyDictionary<string, object?>)?.GetValueOrDefault(key))
            .Distinct()
            .Count() == items.Count;


    static List<HandlerPair> PairsOf(object? pairs) =>
    [
        .. ((IEnumerable<object?>?)pairs ?? []).Cast<IReadOnlyDictionary<string, object?>>()
        .Select(pair => new HandlerPair((string)pair["key"]!, (string)pair["value"]!))
    ];


    static JsonObject ToObject(IReadOnlyList<HandlerPair> pairs)
    {
        var values = new JsonObject();
        foreach (var pair in pairs)
            values[pair.Key] = pair.Value;

        return values;
    }
}
