using System.Text.Json;
using App.Models;
using Tests.Support;

namespace Tests.Controllers;

public sealed class EventControllerTest : TowerTestCase
{
    async Task<JsonElement> CreateAction() =>
        (await PostJson(
            "/api/quick-actions",
            new
            {
                name = "Backup",
                type = "backup.run",
                payload = """{"full":true}""",
            })).AssertCreated()
        .Json();


    async Task<Dictionary<string, List<string?>>> Suggestions() =>
        (await Get("/api/events/suggestions")).AssertOk()
        .Json()
        .EnumerateArray()
        .ToDictionary(
            suggestion => suggestion.GetProperty("source").GetString()!,
            suggestion => suggestion.GetProperty("types")
                .EnumerateArray()
                .Select(type => type.GetString())
                .ToList());


    [Fact]
    public async Task TheRoutesRequireAuthentication()
    {
        (await PostJson(
            "/api/events",
            new
            {
                type = "a.b",
                payload = "{}",
            })).AssertUnauthorized();
        (await Get("/api/quick-actions")).AssertUnauthorized();
        (await Get("/api/events/suggestions")).AssertUnauthorized();
    }


    [Fact]
    public async Task TheSuggestionsGatherTheTypesOfTheWorkspace()
    {
        await LoginAs();
        Assert.Empty(await Suggestions());

        await CreateAction();
        (await PostJson(
            "/api/events",
            new
            {
                type = "notify.phone",
                payload = "{}",
            })).AssertNoContent();
        (await PostJson(
            "/api/events",
            new
            {
                type = "notify.phone",
                payload = "{}",
            })).AssertNoContent();

        var suggestions = await Suggestions();
        Assert.Equal(["history", "quick_action"], suggestions.Keys.Order());
        Assert.Equal(["notify.phone"], suggestions["history"]);
        Assert.Equal(["backup.run"], suggestions["quick_action"]);

        (await Post("/api/auth/logout")).AssertNoContent();
        await LoginAs("grace@tower.test");
        Assert.Empty(await Suggestions());
    }


    [Fact]
    public async Task ATriggeredEventIsJournaledAndAnnounced()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();

        (await PostJson(
            "/api/events",
            new
            {
                type = "deploy.start",
                payload = """{"env":"prod"}""",
            })).AssertNoContent();

        var line = History.Select()
            .Where("type", "event.triggered")
            .First()!;
        Assert.Equal("user", line.Origin);
        Assert.Equal("""{"event":"deploy.start","payload":{"env":"prod"}}""", line.Details);
        Assert.Equal(["user.logged_in", "deploy.start"], announced.Types);
        Assert.Equal("prod", announced.LastPayload.GetProperty("env").GetString());
    }


    [Fact]
    public async Task InvalidEventsAreRefused()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();

        object[] bodies =
        [
            new
            {
                type = "Not Valid",
                payload = "{}",
            },
            new
            {
                type = "a.b",
                payload = "nope",
            },
            new
            {
                type = "a.b",
                payload = "[1]",
            },
            new
            {
                type = "a.b",
                payload = $$"""{"a":"{{new string('x', 20000)}}"}""",
            },
        ];
        foreach (var body in bodies)
            (await PostJson("/api/events", body)).AssertUnprocessableContent();

        Assert.Equal(["user.logged_in"], announced.Types);
    }


    [Fact]
    public async Task AQuickActionIsTriggeredThenDeleted()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        var action = await CreateAction();

        Assert.Equal(
            ["Backup"],
            (await Get("/api/quick-actions")).AssertOk()
            .Json()
            .EnumerateArray()
            .Select(found => found.GetProperty("name").GetString()));

        (await PostJson($"/api/quick-actions/{action.GetProperty("id")}/trigger", new { })).AssertNoContent();
        Assert.Equal("backup.run", announced.Types.Last());
        Assert.True(announced.LastPayload.GetProperty("full").GetBoolean());

        (await Delete($"/api/quick-actions/{action.GetProperty("id")}")).AssertNoContent();
        Assert.Equal(0, (await Get("/api/quick-actions")).Json().GetArrayLength());
    }


    [Fact]
    public async Task AQuickActionDescriptionIsTrimmedAndLimited()
    {
        await LoginAs();

        Assert.Equal(JsonValueKind.Null, (await CreateAction()).GetProperty("description").ValueKind);
        var described = (await PostJson(
                "/api/quick-actions",
                new
                {
                    name = "Deploy",
                    description = "Ships main to production",
                    type = "deploy.start",
                    payload = "{}",
                })).AssertCreated()
            .Json();
        Assert.Equal("Ships main to production", described.GetProperty("description").GetString());
        var blank = (await PostJson(
                "/api/quick-actions",
                new
                {
                    name = "Blank",
                    description = "  ",
                    type = "a.b",
                    payload = "{}",
                })).AssertCreated()
            .Json();
        Assert.Equal(JsonValueKind.Null, blank.GetProperty("description").ValueKind);
        (await PostJson(
            "/api/quick-actions",
            new
            {
                name = "Long",
                description = new string('a', 256),
                type = "a.b",
                payload = "{}",
            })).AssertUnprocessableContent();
    }


    [Fact]
    public async Task QuickActionsStayInTheirWorkspace()
    {
        await LoginAs();
        var action = (await CreateAction()).GetProperty("id").GetInt64();
        (await Post("/api/auth/logout")).AssertNoContent();

        await LoginAs("grace@tower.test");

        Assert.Equal(
            0,
            (await Get("/api/quick-actions")).AssertOk()
            .Json()
            .GetArrayLength());
        (await PostJson($"/api/quick-actions/{action}/trigger", new { })).AssertNotFound();
        (await Delete($"/api/quick-actions/{action}")).AssertNotFound();
    }


    [Fact]
    public async Task AQuickActionAsksForTheValuesOfItsParameters()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        var payload = """{"title": "Deploy {{env=prod}}", "id": {{my_id}}, "env": "{{env}}"}""";
        var action = (await PostJson(
                "/api/quick-actions",
                new
                {
                    name = "Deploy",
                    type = "deploy.start",
                    payload,
                })).AssertCreated()
            .Json();
        Assert.Equal(
            """[{"name":"env","default":"prod"},{"name":"my_id","default":null}]""",
            action.GetProperty("parameters").GetRawText());
        Assert.Equal(
            action.GetProperty("parameters").GetRawText(),
            (await Get("/api/quick-actions")).Json()[0]
            .GetProperty("parameters")
            .GetRawText());

        var trigger = $"/api/quick-actions/{action.GetProperty("id")}/trigger";
        (await PostJson(trigger, new { })).AssertUnprocessableContent()
            .AssertJson(new { error = "Missing values for my_id" });
        (await PostJson(trigger, new { values = new { myid = "5" } })).AssertUnprocessableContent()
            .AssertJson(new { error = "Unknown parameters myid, expected env, my_id" });
        (await PostJson(trigger, new { values = new { my_id = "five" } })).AssertUnprocessableContent();
        Assert.Equal(["user.logged_in"], announced.Types);

        // Bare, the value is JSON; quoted, it stays text
        (await PostJson(trigger, new { values = new { my_id = "5" } })).AssertNoContent();
        Assert.Equal("""{"title": "Deploy prod", "id": 5, "env": "prod"}""", announced.LastPayload.GetRawText());

        (await PostJson(
            trigger,
            new
            {
                values = new
                {
                    my_id = """{"a": [1]}""",
                    env = "staging",
                },
            })).AssertNoContent();
        Assert.Equal(
            """{"title": "Deploy staging", "id": {"a": [1]}, "env": "staging"}""",
            announced.LastPayload.GetRawText());

        // An agent may give JSON values rather than text
        (await PostJson(trigger, new { values = new { my_id = true } })).AssertNoContent();
        Assert.True(announced.LastPayload.GetProperty("id").GetBoolean());
    }


    [Theory]
    [InlineData("""{"enabled": {{enabled=true}}, "list": [{{first}}, "{{second}}"]}""", true)]
    [InlineData("""{"a": {"b": "{{x}}"}}""", true)]
    [InlineData("""{"a": {{x}} {{y}}}""", false)]
    [InlineData("""[{{x}}]""", false)]
    [InlineData("""{"a": "{{env=prod}}", "b": "{{env=dev}}"}""", false)]
    [InlineData("""{"a": "{{env=prod}}", "b": "{{env}}", "c": "{{env=prod}}"}""", true)]
    public async Task AQuickActionPayloadIsAnObjectOnceItsParametersAreGiven(string payload, bool accepted)
    {
        await LoginAs();

        var created = await PostJson(
            "/api/quick-actions",
            new
            {
                name = "A",
                type = "a.b",
                payload,
            });

        Assert.Equal(accepted ? 201 : 422, created.Response.Status);
    }
}
