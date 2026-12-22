using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using App.Domain.Workspaces;
using App.Infrastructure.Security;
using App.Models;
using Cube.Core;
using Cube.Env.Logging;
using Cube.Web.Http;
using Cube.Web.Routing;
using Microsoft.Extensions.Logging;

namespace App.Infrastructure.Mcp;

// The MCP server over the Streamable HTTP transport, without session nor stream: each POST holds one JSON-RPC
// message, answered in JSON. A tool calls its route as the user of the token, on the workspace of the token
public sealed class McpServer(McpToolCatalog catalog, ApiTokenService tokens, WorkspaceSignals signals, Router router)
{
    public const string Name = "Tower";
    public const string Version = "1.0.0";

    public static readonly IReadOnlyList<string> ProtocolVersions =
        ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];

    const string Instructions = """
                                Tower holds the tasks, sprints, Jira issues, merge requests, events and history of one workspace,
                                the one the API token was created for. Tools whose description starts with [write] change data
                                or send events to devices : confirm with the user before calling them. The exception is
                                set_ticket_status, which only informs the user : call it without asking, each time your work on a
                                ticket moves to another step, waits for the user or ends.
                                """;

    const int ParseError = -32700;
    const int InvalidRequest = -32600;
    const int MethodNotFound = -32601;
    const int InvalidParams = -32602;

    static readonly string[] TextTypes =
        ["application/xml", "application/yaml", "application/x-yaml", "application/javascript", "application/sql"];

    // The headers of the agent that a route may read, such as the address of Tower; never its credentials
    static readonly string[] DroppedHeaders =
    [
        "Authorization", "Cookie", "Content-Type", "Content-Length", "Accept", "Mcp-Session-Id", "Mcp-Protocol-Version"
    ];


    public async Task<Response> Handle(Request request, ApiToken token)
    {
        if (request.Method != "POST")
            return Response.Text("This MCP server answers a POST only: it opens no stream", StatusCode.MethodNotAllowed)
                .WithHeaders(new Dictionary<string, string> { ["Allow"] = "POST" });

        JsonElement message;
        try
        {
            message = JsonDocument.Parse(request.Body).RootElement.Clone();
        }
        catch (JsonException)
        {
            return Answer(Error(null, ParseError, "The body is not JSON"), StatusCode.BadRequest);
        }

        if (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("method", out var method)
                                                      || method.ValueKind != JsonValueKind.String)
            return Answer(
                Error(IdOf(message), InvalidRequest, "Expected one JSON-RPC request or notification"),
                StatusCode.BadRequest);

        // A notification, or the answer of the client to a request this server never sends
        if (!message.TryGetProperty("id", out var id))
            return new Response(StatusCode.Accepted);

        var parameters = message.TryGetProperty("params", out var given) && given.ValueKind == JsonValueKind.Object
            ? given
            : default;
        return Answer(
            method.GetString() switch
            {
                "initialize" => Result(id, Initialize(parameters)),
                "ping" => Result(id, new JsonObject()),
                "tools/list" => Result(
                    id,
                    new JsonObject { ["tools"] = new JsonArray([.. (await ToolsOf(token)).Select(Definition)]) }),
                "tools/call" => await Call(id, parameters, token, request),
                var unknown => Error(id, MethodNotFound, $"Unknown method {unknown}"),
            });
    }


    static JsonObject Initialize(JsonElement parameters)
    {
        var requested = parameters.ValueKind == JsonValueKind.Object
                        && parameters.TryGetProperty("protocolVersion", out var version)
                        && version.ValueKind == JsonValueKind.String
            ? version.GetString()
            : null;

        return new JsonObject
        {
            ["protocolVersion"] = ProtocolVersions.Contains(requested) ? requested : ProtocolVersions[0],
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
            ["serverInfo"] = new JsonObject
            {
                ["name"] = Name,
                ["version"] = Version,
            },
            ["instructions"] = Instructions,
        };
    }


    // A read token, or a workspace closed to writing, only sees the read tools
    async Task<IEnumerable<McpToolRoute>> ToolsOf(ApiToken token)
    {
        var canWrite = await tokens.CanWrite(token);
        return catalog.Tools.Where(tool => !tool.Write || canWrite);
    }


    static JsonNode Definition(McpToolRoute tool) =>
        new JsonObject
        {
            ["name"] = tool.Name,
            ["title"] = tool.Title,
            ["description"] = ((tool.Write ? "[write] " : "") + tool.Description).Trim(),
            ["inputSchema"] = tool.InputSchema.DeepClone(),
            ["annotations"] = new JsonObject
            {
                ["title"] = tool.Title,
                ["readOnlyHint"] = !tool.Write,
                ["openWorldHint"] = false,
            },
        };


    async Task<JsonObject> Call(JsonElement id, JsonElement parameters, ApiToken token, Request request)
    {
        if (parameters.ValueKind != JsonValueKind.Object || !parameters.TryGetProperty("name", out var nameElement)
                                                         || nameElement.ValueKind != JsonValueKind.String)
            return Error(id, InvalidParams, "tools/call needs the name of a tool");

        var arguments = parameters.TryGetProperty("arguments", out var given) && given.ValueKind == JsonValueKind.Object
            ? given.EnumerateObject().ToDictionary(argument => argument.Name, argument => argument.Value)
            : [];

        var (result, refusal) = await CallTool(token, nameElement.GetString()!, arguments, request);
        return result is not null ? Result(id, result) : Error(id, InvalidParams, refusal!);
    }


    // The result of the tool, or why it was not called: `request` gives the headers and the address of the caller
    public async Task<(JsonObject? Result, string? Refusal)> CallTool(
        ApiToken token,
        string name,
        Dictionary<string, JsonElement> arguments,
        Request request)
    {
        if ((await ToolsOf(token)).FirstOrDefault(tool => tool.Name == name) is not { } tool)
            return (null, $"Unknown tool {name}");
        if (tool.Slugs.FirstOrDefault(slug => !arguments.ContainsKey(slug)) is { } missing)
            return (null, $"The tool {name} needs the argument {missing}");

        var called = RequestFor(tool, arguments, request);
        var response = await ApiTokenIdentity.ActAs(token, () => Invoke(called));
        await signals.Send(
            token.Workspace,
            WorkspaceSignals.McpCalled,
            new Dictionary<string, object?>
            {
                ["token"] = token.Id,
                ["tool"] = name,
                ["ok"] = response.IsOk,
            });

        return (ResultOf(response, called.Path), null);
    }


    async Task<Response> Invoke(Request called)
    {
        Scope.Current.Provide(called);
        try
        {
            return await router.Route(called);
        }
        catch (Exception exception)
        {
            Logger.Instance.LogError(exception, "The MCP tool on {Method} {Path} failed", called.Method, called.Path);
            return Response.Json(new { error = "Internal error" }, StatusCode.InternalServerError);
        }
    }


    // The slugs go in the path; the other arguments in the query of a GET, in a JSON body otherwise
    static Request RequestFor(McpToolRoute tool, Dictionary<string, JsonElement> arguments, Request request)
    {
        var path = tool.Route.BuildPath([.. tool.Slugs.Select(slug => (object?)SlugValueOf(arguments[slug]))]);
        var values = arguments.Where(argument => !tool.Slugs.Contains(argument.Key)).ToDictionary();
        var headers = request.Headers
            .Where(header => !DroppedHeaders.Contains(header.Key, StringComparer.OrdinalIgnoreCase))
            .ToDictionary(StringComparer.OrdinalIgnoreCase);

        if (tool.Method == "GET")
        {
            var query = values
                .Where(value => value.Value.ValueKind != JsonValueKind.Null)
                .ToDictionary(value => value.Key, value => QueryValueOf(value.Value));
            return new Request("GET", path, query: query, headers: headers, ip: request.Ip, scheme: request.Scheme);
        }

        headers["Content-Type"] = "application/json";
        return new Request(
            tool.Method,
            path,
            headers: headers,
            body: JsonSerializer.Serialize(values),
            ip: request.Ip,
            scheme: request.Scheme);
    }


    static string SlugValueOf(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();


    // As a browser would send it: text, and a list for an array
    static object? QueryValueOf(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Array => value.EnumerateArray()
                .Select(QueryValueOf)
                .ToList(),
            _ => value.GetRawText(),
        };


    static JsonObject ResultOf(Response response, string path)
    {
        var bytes = BytesOf(response);
        if (!response.IsOk)
            return new JsonObject
            {
                ["content"] = new JsonArray(Text($"HTTP {response.Status} : {Encoding.UTF8.GetString(bytes)}")),
                ["isError"] = true,
            };

        var mimeType = (response.Headers.GetValueOrDefault("Content-Type") ?? "application/octet-stream").Split(';')[0]
            .Trim()
            .ToLowerInvariant();
        JsonNode content = bytes.Length == 0
            ? Text("Done")
            : mimeType == "application/json" || mimeType.StartsWith("text/") || TextTypes.Contains(mimeType)
                ? Text(Encoding.UTF8.GetString(bytes))
                : mimeType.StartsWith("image/")
                    ? new JsonObject
                    {
                        ["type"] = "image",
                        ["data"] = Convert.ToBase64String(bytes),
                        ["mimeType"] = mimeType,
                    }
                    : new JsonObject
                    {
                        ["type"] = "resource",
                        ["resource"] = new JsonObject
                        {
                            ["uri"] = $"tower:{path}",
                            ["mimeType"] = mimeType,
                            ["blob"] = Convert.ToBase64String(bytes),
                        },
                    };

        return new JsonObject
        {
            ["content"] = new JsonArray(content),
            ["isError"] = false,
        };
    }


    static byte[] BytesOf(Response response) =>
        response.FilePath is { } file
            ? File.ReadAllBytes(file)
            : response.Content ?? Encoding.UTF8.GetBytes(response.Body);


    static JsonObject Text(string text) =>
        new()
        {
            ["type"] = "text",
            ["text"] = text,
        };


    static JsonNode? IdOf(JsonElement message) =>
        message.ValueKind == JsonValueKind.Object && message.TryGetProperty("id", out var id)
            ? JsonNode.Parse(id.GetRawText())
            : null;


    static JsonObject Result(JsonElement id, JsonNode result) =>
        new()
        {
            ["jsonrpc"] = "2.0",
            ["id"] = JsonNode.Parse(id.GetRawText()),
            ["result"] = result,
        };


    static JsonObject Error(JsonElement id, int code, string message) =>
        Error(JsonNode.Parse(id.GetRawText()), code, message);


    static JsonObject Error(JsonNode? id, int code, string message) =>
        new()
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message,
            },
        };


    static Response Answer(JsonObject message, int status = StatusCode.Ok) =>
        new(status, message.ToJsonString(), new Dictionary<string, string> { ["Content-Type"] = "application/json" });
}
