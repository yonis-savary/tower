using System.Text;
using System.Text.Json;
using App.Domain.LiveHandlers;
using App.Helpers;
using Cube.Web.Http.Rules;

namespace App.Requests.Rules;

public static class LiveHandlerFields
{
    public static Param Name() => Param.String().WithValueCondition(
        name => ((string)name!).Length is > 0 and <= 100,
        "{key} must contain between 1 and 100 characters");

    public static Param Language() => Param.String().InArray([.. LiveHandlerService.Languages]);

    // Kept as written: the indentation of a Python script matters
    public static Param Source() => Param.String(trim: false).WithValueCondition(
        source => ((string)source!).Trim() != "" && Encoding.UTF8.GetByteCount((string)source) <= LiveHandlerService.MaxSourceBytes,
        $"{{key}} must not be empty, and weigh {LiveHandlerService.MaxSourceBytes} bytes at most");

    public static AnyParam Config() => new AnyParam().WithValueCondition(
        config => (config is IReadOnlyDictionary<string, object?> || config is IReadOnlyList<object?> { Count: 0 })
            && JsonSerializer.SerializeToUtf8Bytes(config).Length <= LiveHandlerService.MaxConfigBytes,
        $"{{key}} must be a JSON object of {LiveHandlerService.MaxConfigBytes} bytes at most");

    public static ArrayParam Listen() => ListenRequest.ListenRule().WithValueCondition(
        listen => ((IReadOnlyList<object?>)listen!).Count > 0,
        "{key} must list at least one event pattern");

    // The validated config as stored, an empty list being an empty object
    public static string? ConfigOf(object? validated) =>
        validated switch
        {
            null => null,
            IReadOnlyDictionary<string, object?> config => JsonPayload.Of(config),
            _ => "{}",
        };
}
