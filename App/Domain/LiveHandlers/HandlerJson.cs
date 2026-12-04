using System.Text.Json;
using App.Domain.AccessKeys;
using App.Domain.AccessKeys.Connector;
using App.Domain.Events;

namespace App.Domain.LiveHandlers;

// A live handler written in HandlerJSON: an object of event patterns, each running what the `handlers` section of a
// connector would, checked with the same limits so that the sandbox never refuses it
public static class HandlerJson
{
    static readonly IReadOnlyList<string> HandlerKeys = ["run", "response", "next"];

    static readonly JsonDocumentOptions Options = new() { MaxDepth = 32 };

    // Null for a valid source
    public static string? ErrorOf(string source)
    {
        JsonElement handlers;
        try
        {
            using var document = JsonDocument.Parse(source, Options);
            handlers = document.RootElement.Clone();
        }
        catch (JsonException error)
        {
            return $"the source is not valid JSON: {error.Message}";
        }

        if (handlers.ValueKind != JsonValueKind.Object || !handlers.EnumerateObject().Any())
            return "the source must be a JSON object of event patterns";
        if (handlers.EnumerateObject().Count() > HandlerRules.MaxRules)
            return $"the source lists {HandlerRules.MaxRules} patterns at most";

        foreach (var handler in handlers.EnumerateObject())
        {
            if (!AccessKeyService.ListenPattern().IsMatch(handler.Name))
                return $"pattern \"{handler.Name}\" must be made of lowercase letters, digits, dots, dashes, underscores, * and ?";
            if (HandlerError(handler.Name, handler.Value) is { } error)
                return error;
        }

        return null;
    }

    // The literal types of the next events the handlers send
    public static IReadOnlyList<string> NextTypesOf(string source)
    {
        JsonElement handlers;
        try
        {
            handlers = JsonDocument.Parse(source, Options).RootElement;
        }
        catch (JsonException)
        {
            return [];
        }
        if (handlers.ValueKind != JsonValueKind.Object)
            return [];

        var types = new List<string>();
        foreach (var handler in handlers.EnumerateObject())
        {
            if (handler.Value.ValueKind != JsonValueKind.Object || !handler.Value.TryGetProperty("next", out var next))
                continue;

            foreach (var @event in EventsOf(next) ?? [])
                if (@event.ValueKind == JsonValueKind.Object && @event.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
                    && HandlerRules.IsLiteralType(type.GetString()!))
                    types.Add(type.GetString()!);
        }

        return types;
    }

    static string? HandlerError(string pattern, JsonElement handler)
    {
        // A command or a list of commands alone is the `run` of the handler
        JsonElement? run = handler;
        JsonElement? next = null;
        if (handler.ValueKind == JsonValueKind.Object)
        {
            var unknown = handler.EnumerateObject().Select(property => property.Name).Where(key => !HandlerKeys.Contains(key)).ToList();
            if (unknown.Count > 0)
                return $"\"{pattern}\" has unknown keys {string.Join(", ", unknown)}, expected run, response or next";

            run = handler.TryGetProperty("run", out var given) ? given : null;
            next = handler.TryGetProperty("next", out var events) ? events : null;
        }

        var commands = run switch
        {
            { ValueKind: JsonValueKind.String } command => [command],
            { ValueKind: JsonValueKind.Array } list => list.EnumerateArray().ToList(),
            _ => null,
        };
        if (commands is null || commands.Count == 0 || commands.Count > HandlerRules.MaxCommands)
            return $"\"{pattern}\" must run a command or a list of 1 to {HandlerRules.MaxCommands} commands";

        foreach (var command in commands)
            if (command.ValueKind != JsonValueKind.String || command.GetString()!.Trim() == "" || command.GetString()!.Length > HandlerRules.MaxCommandLength
                || !HandlerRules.IsSplittable(command.GetString()!))
                return $"\"{pattern}\" has a command that is empty, longer than {HandlerRules.MaxCommandLength} characters, or with a quote left open";

        if (next is null || next.Value.ValueKind == JsonValueKind.Null)
            return null;

        var nextEvents = EventsOf(next.Value);
        if (nextEvents is null || nextEvents.Count > EventService.MaxNextEvents)
            return $"\"{pattern}\": next must be an event or a list of {EventService.MaxNextEvents} events at most";

        foreach (var @event in nextEvents)
        {
            if (@event.ValueKind != JsonValueKind.Object
                || @event.EnumerateObject().Any(property => property.Name is not ("type" or "payload"))
                || !@event.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String
                || !HandlerRules.IsEventType(type.GetString()!))
                return $"\"{pattern}\": each next event is {{\"type\": \"lowercase.words\", \"payload\": {{...}}}}";

            if (@event.TryGetProperty("payload", out var payload) && payload.ValueKind is not (JsonValueKind.Object or JsonValueKind.Null))
                return $"\"{pattern}\": the payload of next event \"{type.GetString()}\" must be an object";
        }

        return null;
    }

    // One event, or a list of them
    static List<JsonElement>? EventsOf(JsonElement next) => next.ValueKind switch
    {
        JsonValueKind.Object => [next],
        JsonValueKind.Array => [.. next.EnumerateArray()],
        JsonValueKind.Null => [],
        _ => null,
    };
}
