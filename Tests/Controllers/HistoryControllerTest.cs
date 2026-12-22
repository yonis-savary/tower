using Tests.Support;

namespace Tests.Controllers;

public sealed class HistoryControllerTest : TowerTestCase
{
    [Fact]
    public async Task TheHistoryOfTheCurrentWorkspaceShowsTheLogin()
    {
        await LoginAs();

        var line = (await Get("/api/history")).AssertOk()
            .Json()
            .EnumerateArray()
            .Single();

        Assert.Equal("user.logged_in", line.GetProperty("type").GetString());
        Assert.Equal("""{"email":"ada@tower.test"}""", line.GetProperty("details").GetString());
        Assert.Equal(0, line.GetProperty("children").GetInt64());
    }


    [Fact]
    public async Task TheDeliveriesOfAnotherWorkspaceAreNotFound()
    {
        await LoginAs("grace@tower.test");
        var graceLine = (await Get("/api/history")).Json()
            .EnumerateArray()
            .Single()
            .GetProperty("id")
            .GetInt64();
        (await Post("/api/auth/logout")).AssertNoContent();

        await LoginAs();

        (await Get($"/api/history/{graceLine}/deliveries")).AssertNotFound();
        (await Get("/api/history?before=abc")).AssertUnprocessableContent();
    }
}
