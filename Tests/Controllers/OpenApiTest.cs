using Cube.Web.OpenApi;
using Tests.Support;

namespace Tests.Controllers;

public sealed class OpenApiTest : TowerTestCase
{
    [Fact]
    public void EveryRouteIsDescribed()
    {
        var paths =
            new OpenApiGenerator(new OpenApiConfiguration(outputFile: "openapi.json")).Generate(Router)["paths"]!;

        Assert.Equal("callFlowHookGet", paths["/api/flow-hooks/{key}"]!["get"]!["operationId"]!.GetValue<string>());
        Assert.Equal("callFlowHookPost", paths["/api/flow-hooks/{key}"]!["post"]!["operationId"]!.GetValue<string>());
        Assert.Equal(
            "saveGitHubIntegration",
            paths["/api/integrations/github"]!["put"]!["operationId"]!.GetValue<string>());
    }
}
