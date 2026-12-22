using System.Reflection;
using System.Text.Json.Nodes;
using Cube.Core;
using Cube.Web.OpenApi;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Infrastructure.Mcp;

// A route given to agents as an MCP tool: its path slugs and its request fields are the arguments of the tool
public sealed record McpToolRoute(
    string Name,
    bool Write,
    string Title,
    string Description,
    JsonObject InputSchema,
    IReadOnlyList<string> Slugs,
    Route Route)
{
    public string Method => Route.Methods[0];
}

// The routes marked with [McpTool], described as the OpenAPI document describes them: the tools follow the API
[Shared]
public sealed class McpToolCatalog(Router router) : Component<McpToolCatalog>
{
    readonly Lazy<IReadOnlyList<McpToolRoute>> tools = new(() =>
        [.. router.Routes.Select(Describe).OfType<McpToolRoute>()]);

    public IReadOnlyList<McpToolRoute> Tools => tools.Value;


    public McpToolRoute? Find(string name) => Tools.FirstOrDefault(tool => tool.Name == name);


    static McpToolRoute? Describe(Route route)
    {
        var method = route.Callback.Method;
        if (method.GetCustomAttribute<McpToolAttribute>() is not { } tool)
            return null;
        if (route.Methods.Count != 1)
            throw new InvalidOperationException(
                $"The MCP tool [{tool.Name}] needs a route of one method, {route.Path} has {route.Methods.Count}");

        var endpoint = method.GetCustomAttribute<EndpointAttribute>();
        var document = new OpenApiGenerator(new OpenApiConfiguration(outputFile: "openapi.json")).Generate([route]);
        var operation = (JsonObject)document["paths"]!.AsObject().Single().Value![route.Methods[0].ToLowerInvariant()]!;
        var components = document["components"]?["schemas"] as JsonObject;

        return new McpToolRoute(
            tool.Name,
            tool.Write,
            endpoint?.Summary ?? tool.Name,
            endpoint?.Description ?? "",
            InputSchemaOf(operation, components),
            SlugsOf(route.Path),
            route);
    }


    // The path and query parameters, and the fields of the JSON body, as the properties of one object
    static JsonObject InputSchemaOf(JsonObject operation, JsonObject? components)
    {
        var properties = new JsonObject();
        var required = new List<string>();

        foreach (var parameter in operation["parameters"]?.AsArray() ?? [])
        {
            var name = parameter!["name"]!.GetValue<string>();
            properties[name] = Inlined(parameter["schema"], components, 0);
            if (parameter["required"]?.GetValue<bool>() == true)
                required.Add(name);
        }

        if (operation["requestBody"]?["content"]?["application/json"]?["schema"] is JsonObject body
            && Inlined(body, components, 0) is JsonObject { } schema)
        {
            foreach (var (name, property) in schema["properties"]?.AsObject() ?? [])
                properties[name] = property?.DeepClone();
            foreach (var name in schema["required"]?.AsArray() ?? [])
                required.Add(name!.GetValue<string>());
        }

        var input = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
        };
        if (required.Count > 0)
            input["required"] = new JsonArray([.. required.Distinct().Select(name => (JsonNode)name)]);

        return input;
    }


    // An agent reads one schema per tool: the references to the components of the document are replaced by them
    static JsonNode? Inlined(JsonNode? node, JsonObject? components, int depth)
    {
        if (depth > 16)
            return new JsonObject();

        switch (node)
        {
            case JsonObject { } reference when reference["$ref"]?.GetValue<string>() is { } target:
                var name = target[(target.LastIndexOf('/') + 1)..];
                return Inlined(components?[name], components, depth + 1) ?? new JsonObject();
            case JsonObject { } schema:
                var copy = new JsonObject();
                foreach (var (key, value) in schema)
                    copy[key] = Inlined(value, components, depth + 1);
                return copy;
            case JsonArray { } array:
                return new JsonArray([.. array.Select(item => Inlined(item, components, depth + 1))]);
            default:
                return node?.DeepClone();
        }
    }


    // {int:task} and {key} give `task` and `key`, in their order in the path
    static List<string> SlugsOf(string path) =>
    [
        .. path.Split('/')
            .Where(part => part.Length > 2 && part[0] == '{' && part[^1] == '}')
            .Select(part => part[1..^1])
            .Select(slug => slug[(slug.LastIndexOf(':') + 1)..])
    ];
}
