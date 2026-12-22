using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using App.Domain.Flows.Nodes;
using App.Models;

namespace App.Domain.Flows;

// The base64 of a JSON document carrying the name and the graph of a flow, never what belongs to its workspace: the
// key of a webhook trigger is a URL that starts the flow, and its secrets stay behind
public sealed record FlowCode(string Name, string Graph)
{
    public const int Version = 1;
    public const int MaxLength = (FlowService.MaxGraphBytes + 1024) / 3 * 4 + 4;


    public static string Of(Flow flow)
    {
        var graph = JsonNode.Parse(flow.Graph)!.AsObject();
        foreach (var node in graph["nodes"]?.AsArray().OfType<JsonObject>() ?? [])
        {
            if (node["type"]?.GetValue<string>() == WebhookReceived.TypeName && node["inputs"] is JsonObject inputs)
                inputs.Remove("key");
        }

        var document = new JsonObject
        {
            ["tower_flow"] = Version,
            ["name"] = flow.Name,
            ["graph"] = graph,
        };
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(document.ToJsonString()));
    }


    // The graph of a decoded code is still to be checked by FlowGraphCheck
    public static FlowCode? Decode(string code)
    {
        var compact = string.Concat(code.Where(character => !char.IsWhiteSpace(character)));
        var bytes = new byte[compact.Length * 3 / 4];
        if (!Convert.TryFromBase64String(compact, bytes, out var length)
            || DocumentOf(bytes.AsSpan(0, length)) is not { } document)
            return null;

        if (document["tower_flow"] is not JsonValue version || !version.TryGetValue<int>(out var number)
                                                            || number != Version)
            return null;
        if (document["name"] is not JsonValue name || !name.TryGetValue<string>(out var text)
                                                   || text.Length is 0 or > FlowService.MaxNameLength)
            return null;
        if (document["graph"] is not JsonObject graph)
            return null;

        var json = graph.ToJsonString();
        return Encoding.UTF8.GetByteCount(json) <= FlowService.MaxGraphBytes ? new FlowCode(text, json) : null;
    }


    static JsonObject? DocumentOf(ReadOnlySpan<byte> json)
    {
        try
        {
            return JsonNode.Parse(json) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
