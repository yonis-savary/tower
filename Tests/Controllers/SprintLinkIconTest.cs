using App.Infrastructure.Favicons;
using Cube.Web.Http;
using Cube.Web.Routing;
using Tests.Support;

namespace Tests.Controllers;

public sealed class SprintLinkIconTest : TowerTestCase
{
    static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");

    const string Site = "https://docs.tower.test";

    readonly List<string> reads = [];

    string homePage = "";


    public SprintLinkIconTest()
    {
        Storage.Write("icon.png", Png);
        Route[] site =
        [
            Route.Get("/", (Request request) => Read(request, Response.Html(homePage))),
            Route.Get(
                "/static/icon.png",
                (Request request) => Read(request, Response.File(Storage.GetPath("icon.png")))),
            Route.Get("/favicon.ico", (Request request) => Read(request, Response.File(Storage.GetPath("icon.png")))),
            Route.Get("/not-an-image.png", (Request request) => Read(request, Response.Html("<html>login</html>"))),
        ];
        MockHttp<FaviconPageFetcher>(site);
        MockHttp<FaviconImageFetcher>(site);
    }


    Response Read(Request request, Response response)
    {
        reads.Add(request.Path);
        return response;
    }


    async Task<long> Link(string url)
    {
        var sprint = (await PostJson("/api/sprints", new { name = "Sprint" })).AssertCreated()
            .Json()
            .GetProperty("id")
            .GetInt64();
        return (await PostJson($"/api/sprints/{sprint}/links", new { url })).AssertCreated()
            .Json()
            .GetProperty("id")
            .GetInt64();
    }


    [Fact]
    public async Task TheDeclaredIconIsReadOnceThenServedFromTheCache()
    {
        await LoginAs();
        homePage =
            """<html><head><link rel="apple-touch-icon" href="/apple.png"><link rel="shortcut icon" href="/static/icon.png"></head></html>""";
        var link = await Link($"{Site}/board");

        var icon = (await Get($"/api/sprints/links/{link}/icon")).AssertOk().AssertHeader("Content-Type", "image/png");
        Assert.Equal(Png, File.ReadAllBytes(icon.Response.FilePath!));

        (await Get($"/api/sprints/links/{link}/icon")).AssertOk();
        Assert.Equal(["/", "/static/icon.png"], reads);
    }


    [Fact]
    public async Task WithoutADeclaredImageTheFaviconOfTheSiteIsRead()
    {
        await LoginAs();
        homePage = """<html><head><link rel="icon" href="/not-an-image.png"></head></html>""";
        var link = await Link($"{Site}/doc");

        (await Get($"/api/sprints/links/{link}/icon")).AssertOk().AssertHeader("Content-Type", "image/png");
        Assert.Equal(["/", "/not-an-image.png", "/favicon.ico"], reads);
    }


    [Fact]
    public async Task ADataUriIconIsReadFromThePage()
    {
        await LoginAs();
        homePage = $"""<link href="data:image/png;base64,{Convert.ToBase64String(Png)}" rel=icon>""";
        var link = await Link($"{Site}/doc");

        (await Get($"/api/sprints/links/{link}/icon")).AssertOk().AssertHeader("Content-Type", "image/png");
        Assert.Equal(["/"], reads);
    }


    [Fact]
    public async Task ASiteWithoutIconAnswersNotFound()
    {
        await LoginAs();
        Storage.Delete("icon.png");
        var link = await Link($"{Site}/doc");

        (await Get($"/api/sprints/links/{link}/icon")).AssertNotFound().AssertJson(new { error = "Icon not found" });
    }
}
