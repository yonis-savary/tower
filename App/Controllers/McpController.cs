using App.Infrastructure.Mcp;
using App.Infrastructure.Security;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

[Hidden]
public sealed class McpController(ApiTokenService tokens, McpServer server) : Controller
{
    // Authenticated by an API token, never by a session: no cookie a page could make the browser send opens it
    public override void Routes(Router router) => router.AddRoutes(Route.Any("/mcp", Serve));


    public async Task<Response> Serve(Request request)
    {
        if (BearerAuthentication.TokenOf(request) is not { Length: > 0 } value
            || await tokens.Authenticate(value) is not { } token)
            return Response.Json(new { error = "A valid Tower API token is required" }, StatusCode.Unauthorized)
                .WithHeaders(new Dictionary<string, string> { ["WWW-Authenticate"] = "Bearer realm=\"tower\"" });

        if (await tokens.IsBlocked(token))
            return Response.Json(new { error = "MCP access is blocked for this workspace" }, StatusCode.Forbidden);

        return await server.Handle(request, token);
    }
}
