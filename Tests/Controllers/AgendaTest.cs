using System.Text.Json;
using App.Domain.Agenda;
using App.Models;
using Cube.Data;
using Tests.Support;

namespace Tests.Controllers;

public sealed class AgendaTest : TowerTestCase
{
    const string Range = "from=2026-11-30%2000:00:00&to=2026-12-07%2000:00:00";


    static Dictionary<string, object?> Item(Dictionary<string, object?>? values = null)
    {
        var item = new Dictionary<string, object?>
        {
            ["title"] = "Standup",
            ["starts_at"] = "2026-12-01 09:00:00",
            ["ends_at"] = "2026-12-01 09:15:00",
        };
        foreach (var (key, value) in values ?? [])
            item[key] = value;
        return item;
    }


    // Monday 2026-11-30, on Mondays and Wednesdays
    static Dictionary<string, object?> Weekly(Dictionary<string, object?>? values = null)
    {
        var item = Item(
            new()
            {
                ["starts_at"] = "2026-11-30 09:00:00",
                ["ends_at"] = "2026-11-30 09:15:00",
                ["recurrence"] = new
                {
                    frequency = "weekly",
                    weekdays = new[] { 1, 3 },
                },
            });
        foreach (var (key, value) in values ?? [])
            item[key] = value;
        return item;
    }


    async Task<JsonElement> Create(Dictionary<string, object?> item) =>
        (await PostJson("/api/agenda/items", item)).AssertCreated().Json();


    async Task<List<string?>> Titles(string query = Range) =>
    [
        .. (await Get($"/api/agenda/items?{query}")).AssertOk()
        .Json()
        .EnumerateArray()
        .Select(item => item.GetProperty("title").GetString())
    ];


    // "title day hh:mm" of each listed entry
    async Task<List<string>> Listed(string from = "2026-11-30", string to = "2026-12-14") =>
    [
        .. (await Get($"/api/agenda/items?from={from}%2000:00:00&to={to}%2000:00:00")).AssertOk()
        .Json()
        .EnumerateArray()
        .Select(item =>
            $"{item.GetProperty("title").GetString()} {item.GetProperty("starts_at").GetString()![..10]} {item.GetProperty("starts_at").GetString()![11..16]}")
    ];


    static long Id(JsonElement element) => element.GetProperty("id").GetInt64();


    static long Workspace(User user) => WorkspaceOf(user).Id;


    static Workspace AddWorkspace(User user, string name)
    {
        var workspace = new Workspace
        {
            Name = name,
            Author = user.Id,
        }.Save();
        new WorkspaceMember
        {
            Workspace = workspace.Id,
            User = user.Id,
        }.Save();
        return workspace;
    }


    static DateTime Paris(string local) =>
        DateTimeConfiguration.Resolve()
            .ToUniversalTime(DateTime.Parse(local, System.Globalization.CultureInfo.InvariantCulture));


    async Task SetReminder(long workspace, long? minutes) =>
        (await PutJson(
            $"/api/workspaces/{workspace}",
            new
            {
                name = "Pro",
                accent_color = (string?)null,
                agenda_reminder_minutes = minutes,
            })).AssertOk();


    static long Upcoming() =>
        History.Select()
            .Where("type", AgendaService.UpcomingType)
            .Count();


    [Fact]
    public async Task TheRoutesRequireAuthentication()
    {
        (await Get($"/api/agenda/items?{Range}")).AssertUnauthorized();
        (await PostJson("/api/agenda/items", Item())).AssertUnauthorized();
    }


    [Fact]
    public async Task AnItemIsCreatedMovedAndDeleted()
    {
        var alice = await LoginAs();
        var created = await Create(
            Item(
                new()
                {
                    ["description"] = "Daily",
                    ["link"] = "https://meet.example.com/standup",
                    ["participants"] = new[] { alice.Id },
                }));
        Assert.Equal(Workspace(alice), created.GetProperty("workspace").GetInt64());
        Assert.Equal(
            ["ada@tower.test"],
            created.GetProperty("participants")
                .EnumerateArray()
                .Select(user => user.GetProperty("email").GetString()));
        Assert.StartsWith("2026-12-01T09:00:00+01:00", created.GetProperty("starts_at").GetString());
        Assert.Equal(JsonValueKind.Null, created.GetProperty("occurrence").ValueKind);
        Assert.NotNull(History.FindWhere(new Dictionary<string, object?> { ["type"] = "agenda.item.created" }));

        var moved = (await PutJson(
                $"/api/agenda/items/{Id(created)}",
                Item(
                    new()
                    {
                        ["starts_at"] = "2026-12-02 10:00:00",
                        ["ends_at"] = "2026-12-02 11:00:00",
                    }))).AssertOk()
            .Json();
        Assert.StartsWith("2026-12-02T10:00:00", moved.GetProperty("starts_at").GetString());
        Assert.Equal(0, moved.GetProperty("participants").GetArrayLength());
        Assert.NotNull(History.FindWhere(new Dictionary<string, object?> { ["type"] = "agenda.item.updated" }));

        Assert.Equal(["Standup"], await Titles());

        (await DeleteJson($"/api/agenda/items/{Id(created)}")).AssertNoContent();
        Assert.Empty(await Titles());
        Assert.NotNull(History.FindWhere(new Dictionary<string, object?> { ["type"] = "agenda.item.deleted" }));
    }


    [Fact]
    public async Task AnItemMayHaveItsOwnColor()
    {
        await LoginAs();
        var item = await Create(Item(new() { ["color"] = "#22C55E" }));
        Assert.Equal("#22c55e", item.GetProperty("color").GetString());
        Assert.Equal(
            JsonValueKind.Null,
            (await PutJson($"/api/agenda/items/{Id(item)}", Item(new() { ["color"] = null }))).AssertOk()
            .Json()
            .GetProperty("color")
            .ValueKind);
        Assert.Equal(JsonValueKind.Null, (await Create(Item())).GetProperty("color").ValueKind);
        (await PostJson("/api/agenda/items", Item(new() { ["color"] = "green" }))).AssertUnprocessableContent();
    }


    [Fact]
    public async Task TheListOnlyGivesTheItemsOverlappingTheRange()
    {
        await LoginAs();
        await Create(
            Item(
                new()
                {
                    ["title"] = "Before",
                    ["starts_at"] = "2026-11-29 09:00:00",
                    ["ends_at"] = "2026-11-30 00:00:00",
                }));
        await Create(
            Item(
                new()
                {
                    ["title"] = "Across",
                    ["starts_at"] = "2026-11-29 23:00:00",
                    ["ends_at"] = "2026-11-30 01:00:00",
                }));
        await Create(
            Item(
                new()
                {
                    ["title"] = "Holiday",
                    ["starts_at"] = "2026-12-03 00:00:00",
                    ["ends_at"] = "2026-12-04 00:00:00",
                    ["all_day"] = true,
                }));
        await Create(
            Item(
                new()
                {
                    ["title"] = "After",
                    ["starts_at"] = "2026-12-07 00:00:00",
                    ["ends_at"] = "2026-12-07 01:00:00",
                }));

        Assert.Equal(["Across", "Holiday"], await Titles());
    }


    [Fact]
    public async Task TheListKeepsTheItemsOfTheGivenParticipants()
    {
        var bob = await CreateUser("bob@tower.test");
        var alice = await LoginAs();
        (await PostJson($"/api/workspaces/{Workspace(alice)}/members", new { email = "bob@tower.test" })).AssertOk();

        await Create(
            Item(
                new()
                {
                    ["title"] = "Alice",
                    ["participants"] = new[] { alice.Id },
                }));
        await Create(
            Item(
                new()
                {
                    ["title"] = "Bob",
                    ["participants"] = new[] { bob.Id },
                }));
        await Create(
            Item(
                new()
                {
                    ["title"] = "Both",
                    ["participants"] = new[] { alice.Id, bob.Id },
                }));
        await Create(Item(new() { ["title"] = "Nobody" }));

        Assert.Equal(["Alice", "Both", "Nobody"], await Titles($"{Range}&participants={alice.Id}"));
        Assert.Equal(["Bob", "Both", "Nobody"], await Titles($"{Range}&participants={bob.Id}"));
        Assert.Equal(["Alice", "Bob", "Both", "Nobody"], await Titles($"{Range}&participants={alice.Id},{bob.Id}"));
        Assert.Equal(4, (await Titles()).Count);
        (await Get($"/api/agenda/items?{Range}&participants=bob")).AssertUnprocessableContent();
    }


    [Fact]
    public async Task AnInstantKeepsItsMomentWhateverTheTimezoneOfTheBrowser()
    {
        await LoginAs();
        var item = await Create(
            Item(
                new()
                {
                    ["starts_at"] = "2026-12-01T10:00:00+01:00",
                    ["ends_at"] = "2026-12-01T09:30:00Z",
                }));
        Assert.Equal(
            DateTimeOffset.Parse("2026-12-01T09:00:00Z"),
            DateTimeOffset.Parse(item.GetProperty("starts_at").GetString()!));
        Assert.Equal(
            DateTimeOffset.Parse("2026-12-01T09:30:00Z"),
            DateTimeOffset.Parse(item.GetProperty("ends_at").GetString()!));

        var moved = (await PutJson(
                $"/api/agenda/items/{Id(item)}",
                Item(
                    new()
                    {
                        ["starts_at"] = item.GetProperty("starts_at").GetString(),
                        ["ends_at"] = item.GetProperty("ends_at").GetString(),
                    }))).AssertOk()
            .Json();
        Assert.Equal(item.GetProperty("starts_at").GetString(), moved.GetProperty("starts_at").GetString());

        var listed = (await Get("/api/agenda/items?from=2026-12-01T09:15:00%2B00:00&to=2026-12-01T10:00:00%2B00:00"))
            .AssertOk()
            .Json();
        Assert.Equal([Id(item)], listed.EnumerateArray().Select(Id));

        (await PostJson("/api/agenda/items", Item(new() { ["starts_at"] = "2026-02-30T10:00:00+01:00" })))
            .AssertUnprocessableContent();
        (await PostJson(
            "/api/agenda/items",
            Item(
                new()
                {
                    ["starts_at"] = "2026-12-01T10:00:00+01:00",
                    ["ends_at"] = "2026-12-01T09:00:00Z",
                }))).AssertUnprocessableContent();
    }


    [Fact]
    public async Task InvalidItemsAndRangesAreRefused()
    {
        await LoginAs();

        foreach (var values in new Dictionary<string, object?>[]
                 {
                     new() { ["title"] = "" }, new() { ["ends_at"] = "2026-12-01 09:00:00" },
                     new() { ["starts_at"] = "tomorrow" }, new() { ["link"] = "javascript:alert(1)" },
                 })
            (await PostJson("/api/agenda/items", Item(values))).AssertUnprocessableContent();

        (await Get("/api/agenda/items?from=2026-12-07%2000:00:00&to=2026-11-30%2000:00:00"))
            .AssertUnprocessableContent();
        (await Get("/api/agenda/items?from=2026-01-01%2000:00:00&to=2026-06-01%2000:00:00"))
            .AssertUnprocessableContent();
        (await Get($"/api/agenda/items?{Range}&workspaces=one")).AssertUnprocessableContent();
        Assert.Equal(0, AgendaItem.Select().Count());
    }


    [Fact]
    public async Task ParticipantsAreMembersOfTheWorkspaceOfTheItem()
    {
        var bob = await CreateUser("bob@tower.test");
        var alice = await LoginAs();

        (await PostJson("/api/agenda/items", Item(new() { ["participants"] = new[] { bob.Id } })))
            .AssertUnprocessableContent();

        (await PostJson($"/api/workspaces/{Workspace(alice)}/members", new { email = "bob@tower.test" })).AssertOk();
        var item = await Create(Item(new() { ["participants"] = new[] { bob.Id } }));

        (await Delete($"/api/workspaces/{Workspace(alice)}/members/{bob.Id}")).AssertNoContent();
        Assert.Equal(
            0,
            AgendaItemParticipant.Select()
                .Where("item", Id(item))
                .Count());
    }


    [Fact]
    public async Task EveryWorkspaceOfTheUserIsReadAndWrittenWithoutSwitching()
    {
        var alice = await LoginAs();
        var current = Workspace(alice);
        var perso = AddWorkspace(alice, "Perso").Id;

        await Create(Item(new() { ["title"] = "Pro" }));
        var personal = await Create(
            Item(
                new()
                {
                    ["title"] = "Dentist",
                    ["workspace"] = perso,
                }));
        Assert.Equal(perso, personal.GetProperty("workspace").GetInt64());
        Assert.Equal(
            current,
            (await Get("/api/workspaces/current")).Json()
            .GetProperty("id")
            .GetInt64());

        Assert.Equal(["Pro"], await Titles());
        Assert.Equal(["Dentist", "Pro"], (await Titles($"{Range}&workspaces={current},{perso}")).Order());

        (await PutJson($"/api/agenda/items/{Id(personal)}", Item(new() { ["title"] = "Dentist, moved" }))).AssertOk();
        Assert.Equal(perso, AgendaItem.Find(Id(personal))!.Workspace);
        Assert.Equal(
            "agenda.item.updated",
            History.Select()
                .Where("workspace", perso)
                .Order("id", "DESC")
                .First()!.Type);
    }


    [Fact]
    public async Task TheWorkspacesOfSomeoneElseAreOutOfReach()
    {
        var bob = await LoginAs("bob@tower.test");
        var bobs = Workspace(bob);
        var item = await Create(Item());
        (await Post("/api/auth/logout")).AssertNoContent();
        await LoginAs();

        (await Get($"/api/agenda/items?{Range}&workspaces={bobs}")).AssertNotFound();
        (await PostJson("/api/agenda/items", Item(new() { ["workspace"] = bobs }))).AssertNotFound();
        (await PutJson($"/api/agenda/items/{Id(item)}", Item(new() { ["title"] = "Mine now" }))).AssertNotFound();
        (await DeleteJson($"/api/agenda/items/{Id(item)}")).AssertNotFound();
        Assert.Equal("Standup", AgendaItem.Find(Id(item))!.Title);
    }


    [Fact]
    public async Task UpcomingIsAnnouncedTheSetMinutesBeforeAnItem()
    {
        var alice = await LoginAs();
        await SetReminder(Workspace(alice), 10);
        await Create(Item(new() { ["participants"] = new[] { alice.Id } }));
        await Create(
            Item(
                new()
                {
                    ["title"] = "Holiday",
                    ["starts_at"] = "2026-12-01 09:10:00",
                    ["ends_at"] = "2026-12-02 00:00:00",
                    ["all_day"] = true,
                }));
        var announced = await AnnouncedEvents.Listen();
        var agenda = Inject<AgendaService>();

        await agenda.AnnounceUpcomingAt(Paris("2026-12-01 08:49:00"));
        Assert.Equal(0, Upcoming());

        await agenda.AnnounceUpcomingAt(Paris("2026-12-01 08:50:30"));
        var lines = History.Select()
            .Where("type", AgendaService.UpcomingType)
            .Fetch();
        Assert.Single(lines);
        Assert.Equal("agenda", lines[0].Origin);

        Assert.Equal([AgendaService.UpcomingType], announced.Types);
        var payload = announced.LastPayload;
        Assert.Equal("Standup", payload.GetProperty("title").GetString());
        Assert.Equal(
            ["ada@tower.test"],
            payload.GetProperty("participants")
                .EnumerateArray()
                .Select(user => user.GetProperty("email").GetString()));
        Assert.Equal(10, payload.GetProperty("minutes").GetInt32());
        Assert.StartsWith("2026-12-01T09:00:00+01:00", payload.GetProperty("starts_at").GetString());

        await SetReminder(Workspace(alice), null);
        await agenda.AnnounceUpcomingAt(Paris("2026-12-01 08:50:00"));
        Assert.Equal(1, Upcoming());
    }


    [Fact]
    public async Task ARecurringItemIsListedOncePerOccurrence()
    {
        await LoginAs();
        var created = await Create(Weekly());
        var recurrence = created.GetProperty("recurrence");
        Assert.Equal("weekly", recurrence.GetProperty("frequency").GetString());
        Assert.Equal(1, recurrence.GetProperty("interval").GetInt32());
        Assert.Equal(
            [1, 3],
            recurrence.GetProperty("weekdays")
                .EnumerateArray()
                .Select(day => day.GetInt32()));
        Assert.Equal(JsonValueKind.Null, recurrence.GetProperty("until").ValueKind);
        await Create(
            Item(
                new()
                {
                    ["title"] = "Retro",
                    ["starts_at"] = "2026-12-01 14:00:00",
                    ["ends_at"] = "2026-12-01 15:00:00",
                    ["recurrence"] = new
                    {
                        frequency = "daily",
                        interval = 2,
                        until = "2026-12-05",
                    },
                }));

        Assert.Equal(
            [
                "Standup 2026-11-30 09:00", "Retro 2026-12-01 14:00", "Standup 2026-12-02 09:00",
                "Retro 2026-12-03 14:00", "Retro 2026-12-05 14:00", "Standup 2026-12-07 09:00",
                "Standup 2026-12-09 09:00"
            ],
            await Listed());

        // Past the change of time, an occurrence keeps its time of day
        var later = (await Get("/api/agenda/items?from=2027-06-01%2000:00:00&to=2027-06-08%2000:00:00")).AssertOk()
            .Json();
        Assert.Equal(
            ["2027-06-02", "2027-06-07"],
            later.EnumerateArray().Select(item => item.GetProperty("occurrence").GetString()));
        Assert.Equal(Id(created), Id(later[0]));
        Assert.Equal("2027-06-02T09:00:00+02:00", later[0].GetProperty("starts_at").GetString());
        Assert.Equal("2027-06-02T09:15:00+02:00", later[0].GetProperty("ends_at").GetString());

        // A weekly item without days repeats on the day it starts
        var tuesday = await Create(Item(new() { ["recurrence"] = new { frequency = "weekly" } }));
        Assert.Equal(
            [2],
            tuesday.GetProperty("recurrence")
                .GetProperty("weekdays")
                .EnumerateArray()
                .Select(day => day.GetInt32()));
    }


    [Fact]
    public async Task MonthlyAndYearlyItemsSkipThePeriodsWithoutTheirDay()
    {
        await LoginAs();
        await Create(
            Item(
                new()
                {
                    ["title"] = "Close",
                    ["starts_at"] = "2026-10-31 09:00:00",
                    ["ends_at"] = "2026-10-31 10:00:00",
                    ["recurrence"] = new { frequency = "monthly" },
                }));
        await Create(
            Item(
                new()
                {
                    ["title"] = "Leap",
                    ["starts_at"] = "2024-02-29 09:00:00",
                    ["ends_at"] = "2024-02-29 10:00:00",
                    ["recurrence"] = new { frequency = "yearly" },
                }));

        Assert.Equal(["Close 2026-10-31 09:00"], await Listed("2026-10-30", "2026-12-01"));
        Assert.Equal(["Close 2026-12-31 09:00"], await Listed("2026-12-01", "2027-01-15"));
        Assert.Empty(await Listed("2027-02-01", "2027-03-31"));
        Assert.Equal(["Close 2028-01-31 09:00", "Leap 2028-02-29 09:00"], await Listed("2028-01-15", "2028-03-15"));
    }


    [Fact]
    public async Task AnInvalidRecurrenceIsRefused()
    {
        await LoginAs();

        (await PostJson("/api/agenda/items", Item(new() { ["recurrence"] = new { frequency = "hourly" } })))
            .AssertUnprocessableContent();
        (await PostJson(
            "/api/agenda/items",
            Item(
                new()
                {
                    ["recurrence"] = new
                    {
                        frequency = "daily",
                        interval = 0,
                    },
                }))).AssertUnprocessableContent();
        (await PostJson(
            "/api/agenda/items",
            Item(
                new()
                {
                    ["recurrence"] = new
                    {
                        frequency = "weekly",
                        weekdays = new[] { 8 },
                    },
                }))).AssertUnprocessableContent();
        (await PostJson(
            "/api/agenda/items",
            Item(
                new()
                {
                    ["recurrence"] = new
                    {
                        frequency = "daily",
                        until = "2026-11-30",
                    },
                }))).AssertUnprocessableContent();
        Assert.Equal(0, AgendaItem.Select().Count());
    }


    [Fact]
    public async Task AnOccurrenceIsChangedAlone()
    {
        await LoginAs();
        var series = await Create(Weekly());
        var announced = await AnnouncedEvents.Listen();

        (await PutJson(
            $"/api/agenda/items/{Id(series)}",
            Weekly(
                new()
                {
                    ["occurrence"] = "2026-12-01",
                    ["starts_at"] = "2026-12-01 10:00:00",
                    ["ends_at"] = "2026-12-01 10:15:00",
                }))).AssertNotFound();

        var detached = (await PutJson(
                $"/api/agenda/items/{Id(series)}",
                Weekly(
                    new()
                    {
                        ["title"] = "Late standup",
                        ["occurrence"] = "2026-12-02",
                        ["starts_at"] = "2026-12-02 11:00:00",
                        ["ends_at"] = "2026-12-02 11:15:00",
                    }))).AssertOk()
            .Json();
        Assert.NotEqual(Id(series), Id(detached));
        Assert.Equal(JsonValueKind.Null, detached.GetProperty("recurrence").ValueKind);
        Assert.Equal(JsonValueKind.Null, detached.GetProperty("occurrence").ValueKind);

        Assert.Equal(
            [
                "Standup 2026-11-30 09:00", "Late standup 2026-12-02 11:00", "Standup 2026-12-07 09:00",
                "Standup 2026-12-09 09:00"
            ],
            await Listed());
        Assert.Equal(
            new DateOnly(2026, 12, 2),
            AgendaItemException.FindWhere(new Dictionary<string, object?> { ["item"] = Id(series) })!.OccursOn);

        // Changed already: that occurrence no longer exists
        (await PutJson(
            $"/api/agenda/items/{Id(series)}",
            Weekly(
                new()
                {
                    ["occurrence"] = "2026-12-02",
                    ["starts_at"] = "2026-12-02 11:00:00",
                    ["ends_at"] = "2026-12-02 11:15:00",
                }))).AssertNotFound();

        var payload = announced.PayloadOf(announced.Types.ToList().IndexOf("agenda.item.updated"));
        Assert.Equal(Id(series), payload.GetProperty("series").GetInt64());
        Assert.Equal("2026-12-02", payload.GetProperty("occurrence").GetString());
        Assert.Equal("occurrence", payload.GetProperty("scope").GetString());
    }


    [Fact]
    public async Task TheFollowingOccurrencesAreSplitIntoANewItem()
    {
        await LoginAs();
        var series = await Create(
            Weekly(
                new()
                {
                    ["recurrence"] = new
                    {
                        frequency = "weekly",
                        weekdays = new[] { 1, 3 },
                        until = "2026-12-31",
                    },
                }));
        (await DeleteJson($"/api/agenda/items/{Id(series)}?occurrence=2026-12-09")).AssertNoContent();

        var following = (await PutJson(
                $"/api/agenda/items/{Id(series)}",
                Weekly(
                    new()
                    {
                        ["occurrence"] = "2026-12-07",
                        ["scope"] = "following",
                        ["starts_at"] = "2026-12-07 09:30:00",
                        ["ends_at"] = "2026-12-07 09:45:00",
                        ["recurrence"] = new
                        {
                            frequency = "weekly",
                            weekdays = new[] { 1, 3 },
                            until = "2026-12-31",
                        },
                    }))).AssertOk()
            .Json();

        Assert.NotEqual(Id(series), Id(following));
        Assert.Equal(
            "2026-12-31",
            following.GetProperty("recurrence")
                .GetProperty("until")
                .GetString());
        Assert.Equal(new DateOnly(2026, 12, 6), AgendaItem.Find(Id(series))!.RecurrenceUntil);
        // The occurrence removed before the split stays removed
        Assert.Equal(
            [
                "Standup 2026-11-30 09:00", "Standup 2026-12-02 09:00", "Standup 2026-12-07 09:30",
                "Standup 2026-12-14 09:30", "Standup 2026-12-16 09:30"
            ],
            await Listed("2026-11-30", "2026-12-17"));
    }


    [Fact]
    public async Task TheWholeSeriesMovesAsAnOccurrenceDoes()
    {
        await LoginAs();
        var series = await Create(Weekly());
        (await DeleteJson($"/api/agenda/items/{Id(series)}?occurrence=2026-12-07")).AssertNoContent();

        // Wednesday 9:00 to Thursday 14:00, the rule sent back as it was
        var moved = (await PutJson(
                $"/api/agenda/items/{Id(series)}",
                Weekly(
                    new()
                    {
                        ["occurrence"] = "2026-12-02",
                        ["scope"] = "series",
                        ["starts_at"] = "2026-12-03 14:00:00",
                        ["ends_at"] = "2026-12-03 15:00:00",
                    }))).AssertOk()
            .Json();

        Assert.Equal(Id(series), Id(moved));
        Assert.Equal(
            [2, 4],
            moved.GetProperty("recurrence")
                .GetProperty("weekdays")
                .EnumerateArray()
                .Select(day => day.GetInt32()));
        Assert.Equal(
            ["Standup 2026-12-01 14:00", "Standup 2026-12-03 14:00", "Standup 2026-12-10 14:00"],
            await Listed());

        // The rule changed: it is taken as sent
        (await PutJson(
            $"/api/agenda/items/{Id(series)}",
            Weekly(
                new()
                {
                    ["occurrence"] = "2026-12-03",
                    ["scope"] = "series",
                    ["starts_at"] = "2026-12-03 14:00:00",
                    ["ends_at"] = "2026-12-03 15:00:00",
                    ["recurrence"] = new
                    {
                        frequency = "weekly",
                        weekdays = new[] { 5 },
                    },
                }))).AssertOk();
        Assert.Equal(["Standup 2026-12-04 14:00", "Standup 2026-12-11 14:00"], await Listed());

        // Without a rule, the item happens once, on the dates sent
        (await PutJson(
            $"/api/agenda/items/{Id(series)}",
            Item(
                new()
                {
                    ["occurrence"] = "2026-12-11",
                    ["scope"] = "series",
                    ["starts_at"] = "2026-12-11 14:00:00",
                    ["ends_at"] = "2026-12-11 15:00:00",
                }))).AssertOk();
        Assert.Equal(["Standup 2026-12-11 14:00"], await Listed());
        Assert.Equal(0, AgendaItemException.Select().Count());
    }


    [Fact]
    public async Task OccurrencesAreDeletedAloneTheFollowingOnesOrAll()
    {
        await LoginAs();
        var series = await Create(Weekly());
        var announced = await AnnouncedEvents.Listen();

        (await DeleteJson($"/api/agenda/items/{Id(series)}?occurrence=2026-12-01")).AssertNotFound();
        (await DeleteJson($"/api/agenda/items/{Id(series)}?occurrence=2026-12-02")).AssertNoContent();
        Assert.Equal(
            ["Standup 2026-11-30 09:00", "Standup 2026-12-07 09:00", "Standup 2026-12-09 09:00"],
            await Listed());

        (await DeleteJson($"/api/agenda/items/{Id(series)}?occurrence=2026-12-09&scope=following")).AssertNoContent();
        Assert.Equal(["Standup 2026-11-30 09:00", "Standup 2026-12-07 09:00"], await Listed());
        Assert.Equal(new DateOnly(2026, 12, 8), AgendaItem.Find(Id(series))!.RecurrenceUntil);

        var deleted = announced.PayloadOf(0);
        Assert.Equal("2026-12-02", deleted.GetProperty("occurrence").GetString());
        Assert.Equal("occurrence", deleted.GetProperty("scope").GetString());
        Assert.StartsWith("2026-12-02T09:00", deleted.GetProperty("starts_at").GetString());

        (await DeleteJson($"/api/agenda/items/{Id(series)}?occurrence=2026-12-07&scope=series")).AssertNoContent();
        Assert.Empty(await Listed());
        Assert.Equal(0, AgendaItemException.Select().Count());
    }


    [Fact]
    public async Task UpcomingIsAnnouncedBeforeEachOccurrence()
    {
        var alice = await LoginAs();
        await SetReminder(Workspace(alice), 10);
        var series = await Create(Weekly());
        (await DeleteJson($"/api/agenda/items/{Id(series)}?occurrence=2026-12-07")).AssertNoContent();
        var announced = await AnnouncedEvents.Listen();

        var agenda = Inject<AgendaService>();
        await agenda.AnnounceUpcomingAt(Paris("2026-12-01 08:50:00"));
        await agenda.AnnounceUpcomingAt(Paris("2026-12-07 08:50:00"));
        Assert.Equal(0, Upcoming());

        await agenda.AnnounceUpcomingAt(Paris("2026-12-09 08:50:00"));
        Assert.Equal([AgendaService.UpcomingType], announced.Types);
        Assert.Equal("2026-12-09", announced.LastPayload.GetProperty("occurrence").GetString());
        Assert.StartsWith("2026-12-09T09:00", announced.LastPayload.GetProperty("starts_at").GetString());
    }
}
