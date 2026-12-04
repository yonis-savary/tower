using System.Text.Json;
using App.Domain.Events;
using App.Models;
using Cube.Data;
using Tests.Support;

namespace Tests.Controllers;

public sealed class ScheduledEventControllerTest : TowerTestCase
{
    static DateTimeConfiguration Dates => DateTimeConfiguration.Resolve();

    async Task<JsonElement> CreateSchedule(string? cron = "0 9 * * 1-5", string? runAt = null) =>
        (await PostJson("/api/scheduled-events", Body(cron, runAt))).AssertCreated().Json();

    static Dictionary<string, object?> Body(string? cron, string? runAt, string type = "standup.remind")
    {
        var body = new Dictionary<string, object?> { ["name"] = "Standup", ["type"] = type, ["payload"] = """{"room":"blue"}""" };
        if (cron is not null)
            body["cron"] = cron;
        if (runAt is not null)
            body["run_at"] = runAt;
        return body;
    }

    // In the application timezone, as the scheduler runs
    static Task TriggerDueAt(int year, int month, int day, int hour, int minute, int second = 0) =>
        Inject<ScheduledEventService>().TriggerDueAt(Dates.ToUniversalTime(new DateTime(year, month, day, hour, minute, second)));

    async Task<JsonElement> FirstSchedule() => (await Get("/api/scheduled-events")).AssertOk().Json()[0];

    [Fact]
    public async Task TheRoutesRequireAuthentication()
    {
        (await Get("/api/scheduled-events")).AssertUnauthorized();
        (await PostJson("/api/scheduled-events", Body("* * * * *", null))).AssertUnauthorized();
    }

    [Fact]
    public async Task ARecurringScheduleIsCreatedUpdatedAndDeleted()
    {
        await LoginAs();
        var schedule = await CreateSchedule();

        Assert.Equal("0 9 * * 1-5", schedule.GetProperty("cron").GetString());
        Assert.Equal(JsonValueKind.Null, schedule.GetProperty("run_at").ValueKind);
        Assert.True(schedule.GetProperty("enabled").GetBoolean());
        AssertModelExists<History>(new Dictionary<string, object?> { ["type"] = "schedule.created" });

        var updated = (await PutJson($"/api/scheduled-events/{schedule.GetProperty("id")}", new { name = "Retro", type = "retro.remind", payload = "{}", cron = "*/15 * * * *", enabled = false })).AssertOk().Json();
        Assert.Equal("Retro", updated.GetProperty("name").GetString());
        Assert.Equal("retro.remind", updated.GetProperty("type").GetString());
        Assert.Equal("*/15 * * * *", updated.GetProperty("cron").GetString());
        Assert.False(updated.GetProperty("enabled").GetBoolean());
        AssertModelExists<History>(new Dictionary<string, object?> { ["type"] = "schedule.disabled" });

        (await Delete($"/api/scheduled-events/{schedule.GetProperty("id")}")).AssertNoContent();
        Assert.Equal(0, (await Get("/api/scheduled-events")).Json().GetArrayLength());
        AssertModelExists<History>(new Dictionary<string, object?> { ["type"] = "schedule.deleted" });
    }

    [Fact]
    public async Task AOneTimeScheduleGetsItsCronFromItsDate()
    {
        await LoginAs();

        var schedule = await CreateSchedule(cron: null, runAt: "2099-06-05 08:07:00");

        Assert.Equal("7 8 5 6 *", schedule.GetProperty("cron").GetString());
        Assert.StartsWith("2099-06-05T08:07:00", schedule.GetProperty("run_at").GetString());
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("* * * * *", "2099-01-01 10:00:00")]
    [InlineData("every day", null)]
    [InlineData("61 * * * *", null)]
    [InlineData("*/0 * * * *", null)]
    [InlineData(null, "2000-01-01 10:00:00")]
    [InlineData(null, "tomorrow")]
    public async Task AnInvalidTimingIsRefused(string? cron, string? runAt)
    {
        await LoginAs();

        (await PostJson("/api/scheduled-events", Body(cron, runAt))).AssertUnprocessableContent();
        Assert.Equal(0, (await Get("/api/scheduled-events")).Json().GetArrayLength());
    }

    [Fact]
    public async Task AnInvalidTypeIsRefused()
    {
        await LoginAs();

        (await PostJson("/api/scheduled-events", Body("* * * * *", null, type: "Not Valid"))).AssertUnprocessableContent();
    }

    [Fact]
    public async Task ARecurringScheduleTriggersOnMatchingMinutes()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        var schedule = await CreateSchedule();

        // 2099-06-05 is a Friday, 2099-06-06 a Saturday
        await TriggerDueAt(2099, 6, 6, 9, 0);
        await TriggerDueAt(2099, 6, 5, 9, 1);
        Assert.Equal(["user.logged_in"], announced.Types);

        await TriggerDueAt(2099, 6, 5, 9, 0, 42);
        Assert.Equal("standup.remind", announced.Types.Last());
        Assert.Equal("blue", announced.LastPayload.GetProperty("room").GetString());

        var line = History.Select().Where("type", "event.triggered").First()!;
        Assert.Equal("schedule", line.Origin);
        Assert.Equal("""{"event":"standup.remind","payload":{"room":"blue"},"schedule":"Standup"}""", line.Details);

        var listed = await FirstSchedule();
        Assert.StartsWith("2099-06-05T09:00:00", listed.GetProperty("last_run_at").GetString());
        Assert.True(listed.GetProperty("enabled").GetBoolean());

        (await PutJson($"/api/scheduled-events/{schedule.GetProperty("id")}", new { name = "Standup", type = "standup.remind", payload = "{}", cron = "0 9 * * 1-5", enabled = false })).AssertOk();
        await TriggerDueAt(2099, 6, 8, 9, 0);
        Assert.Equal(2, announced.Types.Count);
    }

    [Fact]
    public async Task AWeeklyScheduleTriggersOnEachListedDay()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        await CreateSchedule("30 8 * * 1,2,4");

        // 2099-06-08 is a Monday
        foreach (var day in Enumerable.Range(8, 5))
            await TriggerDueAt(2099, 6, day, 8, 30);

        Assert.Equal(3, announced.Types.Count(type => type == "standup.remind"));
    }

    [Fact]
    public async Task AOneTimeScheduleTriggersOnceThenStops()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        await CreateSchedule(cron: null, runAt: "2099-06-05 08:07:00");

        // Same day and time, another year: the cron matches, the date does not
        await TriggerDueAt(2098, 6, 5, 8, 7);
        Assert.DoesNotContain("standup.remind", announced.Types);

        await TriggerDueAt(2099, 6, 5, 8, 7);
        Assert.Single(announced.Types, type => type == "standup.remind");
        Assert.False((await FirstSchedule()).GetProperty("enabled").GetBoolean());

        await TriggerDueAt(2100, 6, 5, 8, 7);
        Assert.Single(announced.Types, type => type == "standup.remind");
    }

    [Fact]
    public async Task AOneTimeScheduleWithAnOffsetRunsAtItsMoment()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        var local = Dates.ToApplicationTime(new DateTime(2099, 6, 5, 6, 7, 0, DateTimeKind.Utc));

        var schedule = await CreateSchedule(cron: null, runAt: "2099-06-05T06:07:00Z");

        Assert.Equal($"7 {local.Hour} 5 6 *", schedule.GetProperty("cron").GetString());
        Assert.Equal(local, DateTimeOffset.Parse(schedule.GetProperty("run_at").GetString()!));
        await Inject<ScheduledEventService>().TriggerDueAt(new DateTime(2099, 6, 5, 6, 7, 0, DateTimeKind.Utc));
        Assert.Single(announced.Types, type => type == "standup.remind");
    }

    [Fact]
    public async Task AMissedOneTimeScheduleIsDroppedWithoutTriggering()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        await CreateSchedule(cron: null, runAt: "2099-06-05 08:07:00");

        await TriggerDueAt(2099, 6, 5, 8, 8);

        Assert.DoesNotContain("standup.remind", announced.Types);
        Assert.False(ScheduledEvent.Select().Where("name", "Standup").First()!.Enabled);
    }

    [Fact]
    public async Task AManualTriggerKeepsTheSchedule()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        var schedule = await CreateSchedule(cron: null, runAt: "2099-06-05 08:07:00");

        (await Post($"/api/scheduled-events/{schedule.GetProperty("id")}/trigger")).AssertNoContent();

        Assert.Equal("standup.remind", announced.Types.Last());
        Assert.Equal("user", History.Select().Where("type", "event.triggered").First()!.Origin);
        var listed = await FirstSchedule();
        Assert.True(listed.GetProperty("enabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, listed.GetProperty("last_run_at").ValueKind);
    }

    [Fact]
    public async Task SchedulesStayInTheirWorkspace()
    {
        await LoginAs();
        var schedule = (await CreateSchedule()).GetProperty("id").GetInt64();
        (await Post("/api/auth/logout")).AssertNoContent();

        await LoginAs("grace@tower.test");

        Assert.Equal(0, (await Get("/api/scheduled-events")).AssertOk().Json().GetArrayLength());
        (await PutJson($"/api/scheduled-events/{schedule}", new { name = "Mine", type = "a.b", payload = "{}", cron = "* * * * *", enabled = true })).AssertNotFound();
        (await Post($"/api/scheduled-events/{schedule}/trigger")).AssertNotFound();
        (await Delete($"/api/scheduled-events/{schedule}")).AssertNotFound();
    }
}
