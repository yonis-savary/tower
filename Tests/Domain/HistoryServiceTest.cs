using App.Channels;
using App.Domain.Histories;
using App.Domain.Workspaces;
using App.Models;
using Cube.Testing;

namespace Tests.Domain;

public sealed class HistoryServiceTest : CubeTestCase
{
    readonly HistoryService history = new(new WorkspaceSignals(new WorkspaceDevicesChannel()));
    readonly Workspace workspace;


    public HistoryServiceTest()
    {
        var user = new User
        {
            Email = "ada@tower.test",
            PasswordHash = "x",
            CreatedAt = DateTime.UtcNow,
        }.Save();
        workspace = new Workspace
        {
            Name = "Tower",
            Author = user.Id,
        }.Save();
    }


    [Fact]
    public async Task APageListsTheLinesOfTheWorkspaceNewestFirstWithoutTheirChildren()
    {
        var first = await history.Log(workspace.Id, "task.created");
        var second = await history.Log(workspace.Id, "beacon.opened");
        await history.Log(workspace.Id, "probe.hit", parent: second.Id);

        Assert.Equal([second.Id, first.Id], (await history.Page(workspace.Id)).Select(line => line.Id));
        Assert.Equal([first.Id], (await history.Page(workspace.Id, before: second.Id)).Select(line => line.Id));
        Assert.Equal(["probe.hit"], (await history.Page(workspace.Id, parent: second.Id)).Select(line => line.Type));
        Assert.Equal(1, history.CountChildren(second.Id));
    }


    [Fact]
    public async Task DetailsStayAnObjectAndKeepTheirAccents()
    {
        var empty = await history.Log(workspace.Id, "task.created");
        var accented = await history.Log(
            workspace.Id,
            "task.created",
            new Dictionary<string, object?> { ["title"] = "Réunion d'équipe" });

        Assert.Equal("{}", empty.Details);
        Assert.Equal("""{"title":"Réunion d'équipe"}""", accented.Details);
    }


    [Fact]
    public async Task RecentEventsAreTheEventsAndTheIntegrationLines()
    {
        var triggered = await history.Log(workspace.Id, "event.triggered");
        var merged = await history.Log(workspace.Id, "pr.merged");
        await history.Log(workspace.Id, "task.created");
        await history.LogDelivery(triggered.Id, "device-1", "laptop", "{}");

        var recent = await history.RecentEvents(workspace.Id, 15);

        Assert.Equal([merged.Id, triggered.Id], recent.Select(line => line.Id));
        Assert.Single(recent.Last().EventDeliveries.Values);
    }


    [Fact]
    public async Task ThePurgeRemovesExpiredLinesWithTheirChildrenAndDeliveries()
    {
        var expired = await history.Log(workspace.Id, "beacon.opened");
        expired.CreatedAt = DateTime.UtcNow.AddDays(-40);
        expired.Save();
        var youngChild = await history.Log(workspace.Id, "probe.hit", parent: expired.Id);
        await history.LogDelivery(youngChild.Id, "device-1", null, "{}");
        var kept = await history.Log(workspace.Id, "task.created");

        history.PurgeExpired(new HistoryConfiguration());

        Assert.Equal(
            [kept.Id],
            History.Select()
                .Fetch()
                .Select(line => line.Id));
        Assert.Empty(EventDelivery.Select().Fetch());
    }
}
