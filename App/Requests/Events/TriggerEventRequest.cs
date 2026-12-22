using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using App.Helpers;
using Cube.Web.Http;
using Cube.Web.Http.Rules;

namespace App.Requests.Events;

public sealed partial class TriggerEventRequest : Request
{
    public const int MaxPayloadBytes = 16384;


    public override Rule GetRules() => Param.Object(EventRules());


    public static Dictionary<string, Rule> EventRules() =>
        new()
        {
            ["type"] = TypeRule(),
            // Kept as text: decoding it would turn an empty object into an empty list
            ["payload"] = Param.String()
                .WithValueCondition(
                    payload => IsPayload((string)payload!),
                    "{key} must be a JSON object of 16 KiB at most"),
        };


    public static Param TypeRule() =>
        Param.String()
            .WithValueCondition(
                type => IsType((string)type!),
                "{key} must be lowercase words separated by dots, 100 characters at most");


    public static bool IsType(string type) => type.Length <= 100 && EventType().IsMatch(type);


    public static bool IsPayload(string payload) =>
        Encoding.UTF8.GetByteCount(payload) <= MaxPayloadBytes && JsonPayload.IsObject(payload);


    // The payload as a decoded JSON object, as a connector sends it inside its own message
    public static AnyParam ObjectPayloadRule() =>
        new AnyParam().WithValueCondition(
            payload => payload is IReadOnlyDictionary<string, object?>
                       && JsonSerializer.SerializeToUtf8Bytes(payload).Length <= MaxPayloadBytes,
            "{key} must be a JSON object of 16 KiB at most");


    [GeneratedRegex(@"^[a-z0-9_-]+(\.[a-z0-9_-]+)*$")]
    private static partial Regex EventType();
}
