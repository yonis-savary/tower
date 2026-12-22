using App.Domain.Release;
using App.Middlewares;
using App.Models;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class HealthController(DegradedMode degradedMode) : Controller
{
    public override void Routes(Router router)
    {
        router.Group("/api", routes: [Route.Get("/health", Health)]);
        router.Group("/api", [typeof(IsAuthenticated)], routes: [Route.Get("/release", Release)]);
    }


    [Endpoint(
        "Health",
        Description = "Answers 200 once the application boots and reaches its database : the check that follows a deployment (Docker/release.sh)",
        OperationId = "health")]
    [RawResponse(Json = """{"status": "ok"}""")]
    public static async Task<object> Health(Request request)
    {
        await User.Select().ExistsAsync();
        return new { status = "ok" };
    }


    [Endpoint(
        "Release",
        Description = "Whether the instance runs in degraded mode : a deploy failed its health checks and the previous release was brought back, until an admin deploys again. `since` is when and `failing` the status the failed release answered, both empty out of degraded mode",
        OperationId = "getRelease")]
    [RawResponse(Json = """{"degraded": true, "since": "2026-12-01T17:13:25+00:00", "failing": "500"}""")]
    public object Release(Request request)
    {
        var degraded = degradedMode.Current();
        return new
        {
            degraded = degraded is not null,
            since = degraded?.Since ?? "",
            failing = degraded?.Failing ?? "",
        };
    }
}
