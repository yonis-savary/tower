using System.Text.Json;
using App.Models;
using Cube.Data;
using Tests.Support;

namespace Tests.Controllers;

public sealed class TaskControllerTest : TowerTestCase
{
    async Task<JsonElement> NewTask(string title, long? sprint = null) =>
        (await PostJson(
            "/api/tasks",
            new
            {
                title,
                sprint,
            })).AssertCreated()
        .Json();


    async Task<JsonElement> NewSprint(string name = "Sprint 1") =>
        (await PostJson("/api/sprints", new { name })).AssertCreated().Json();


    Task<Cube.Testing.ResponseAssert> Move(JsonElement task, long? sprint, string status, long[]? ordered = null) =>
        ordered is null
            ? PutJson(
                $"/api/tasks/{Id(task)}/move",
                new
                {
                    sprint,
                    status,
                })
            : PutJson(
                $"/api/tasks/{Id(task)}/move",
                new
                {
                    sprint,
                    status,
                    ordered,
                });


    async Task<List<string?>> Titles() =>
    [
        .. (await Get("/api/tasks")).AssertOk()
        .Json()
        .EnumerateArray()
        .Select(task => task.GetProperty("title").GetString())
    ];


    async Task<JsonElement> FirstSprint() => (await Get("/api/sprints")).AssertOk().Json()[0];


    async Task SwitchTo(string email)
    {
        (await Post("/api/auth/logout")).AssertNoContent();
        await LoginAs(email);
    }


    static long Id(JsonElement element) => element.GetProperty("id").GetInt64();


    static DocPage NewDocPage(User author, string title, long? parent = null) =>
        new DocPage
        {
            Workspace = WorkspaceOf(author).Id,
            Parent = parent,
            Title = title,
            Content = "",
            Tags = "[]",
            Version = 1,
            CreatedBy = author.Id,
            UpdatedBy = author.Id,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        }.Save();


    static Diagram NewDiagram(User author, string title) =>
        new Diagram
        {
            Workspace = WorkspaceOf(author).Id,
            Title = title,
            Content = "{}",
            Version = 1,
            CreatedBy = author.Id,
            UpdatedBy = author.Id,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        }.Save();


    [Fact]
    public async Task TheRoutesRequireAuthentication()
    {
        (await Get("/api/tasks")).AssertUnauthorized();
        (await Get("/api/sprints")).AssertUnauthorized();
        (await PostJson("/api/tasks/notes/preview", new { text = "Task" })).AssertUnauthorized();
        (await Get("/api/tasks/timeline?from=2026-11-01&to=2026-11-30")).AssertUnauthorized();
    }


    [Fact]
    public async Task ANewTaskGoesAtTheEndOfTheBacklog()
    {
        await LoginAs();
        var first = await NewTask("First");
        var second = await NewTask("Second");

        Assert.Equal("todo", first.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, first.GetProperty("sprint").ValueKind);
        Assert.Equal(first.GetProperty("position").GetInt64() + 1, second.GetProperty("position").GetInt64());
        Assert.Equal(["First", "Second"], await Titles());
    }


    [Fact]
    public async Task TasksMoveBetweenAndInsideColumns()
    {
        await LoginAs();
        var sprint = Id(await NewSprint());
        var a = await NewTask("A", sprint);
        var b = await NewTask("B", sprint);

        var moved = (await Move(b, sprint, "in_review", [Id(b), Id(a)])).AssertOk().Json();
        Assert.Equal("in_review", moved.GetProperty("status").GetString());
        Assert.Equal(["B", "A"], await Titles());

        (await Move(a, sprint, "in_review", [Id(a), Id(b)])).AssertOk();
        Assert.Equal(["A", "B"], await Titles());
    }


    [Fact]
    public async Task SeveralSprintsAreActiveAndClosingOneKeepsItsTasks()
    {
        await LoginAs();
        var first = Id(await NewSprint("One"));
        var second = Id(await NewSprint("Two"));
        var planned = Id(await NewSprint("Three"));
        var task = await NewTask("Unfinished", first);

        Assert.Equal(
            "active",
            (await Post($"/api/sprints/{first}/open")).AssertOk()
            .Json()
            .GetProperty("state")
            .GetString());
        Assert.Equal(
            "active",
            (await Post($"/api/sprints/{second}/open")).AssertOk()
            .Json()
            .GetProperty("state")
            .GetString());
        (await Post($"/api/sprints/{first}/open")).AssertOk();

        (await Post($"/api/sprints/{planned}/close")).AssertConflict();
        Assert.Equal(
            "closed",
            (await Post($"/api/sprints/{first}/close")).AssertOk()
            .Json()
            .GetProperty("state")
            .GetString());

        var stored = (await Get("/api/tasks")).Json()[0];
        Assert.Equal(first, stored.GetProperty("sprint").GetInt64());
        Assert.Equal("todo", stored.GetProperty("status").GetString());

        var states = (await Get("/api/sprints")).Json()
            .EnumerateArray()
            .Select(sprint => sprint.GetProperty("state").GetString());
        Assert.Equal(["closed", "active", "planned"], states);
        (await Move(task, second, "todo")).AssertOk();
        (await Move(task, first, "todo")).AssertUnprocessableContent();
        (await PostJson(
            "/api/tasks",
            new
            {
                title = "Late",
                sprint = first,
            })).AssertUnprocessableContent();
    }


    [Fact]
    public async Task TheHistoryTellsWhoChangedTheStatus()
    {
        await LoginAs();
        var task = await NewTask("Tracked");

        (await Move(task, null, "in_progress")).AssertOk();
        (await PutJson(
            $"/api/tasks/{Id(task)}",
            new
            {
                title = "Renamed",
                description = "Why",
            })).AssertOk();

        var lines = (await Get($"/api/tasks/{Id(task)}/history")).AssertOk().Json();
        Assert.Equal(
            ["task.updated", "task.status_changed", "task.created"],
            lines.EnumerateArray().Select(line => line.GetProperty("type").GetString()));
        Assert.Equal("ada@tower.test", lines[1].GetProperty("author").GetString());
        Assert.Contains("\"to\":\"in_progress\"", lines[1].GetProperty("details").GetString());
    }


    [Fact]
    public async Task TheChangesAreAnnouncedToTheDevices()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        var sprint = Id(await NewSprint());
        var task = await NewTask("Deploy", sprint);
        (await Move(task, sprint, "in_progress")).AssertOk();

        Assert.Equal(["user.logged_in", "sprint.created", "task.created", "task.status_changed"], announced.Types);
        var payload = announced.LastPayload;
        Assert.Equal(Id(task), payload.GetProperty("task").GetInt64());
        Assert.Equal("Deploy", payload.GetProperty("title").GetString());
        Assert.Equal(sprint, payload.GetProperty("sprint").GetInt64());
        Assert.Equal(
            ["todo", "in_progress"],
            [payload.GetProperty("from").GetString(), payload.GetProperty("to").GetString()]);
    }


    [Fact]
    public async Task ATaskKeepsASingleLink()
    {
        await LoginAs();
        var task = (await PostJson(
                "/api/tasks",
                new
                {
                    title = "Spec",
                    link = "https://example.com/spec",
                })).AssertCreated()
            .Json();
        Assert.Equal("https://example.com/spec", task.GetProperty("link").GetString());
        Assert.Equal(JsonValueKind.Null, (await NewTask("No link")).GetProperty("link").ValueKind);

        // Left out, the link is kept; null removes it
        Assert.Equal(
            "https://example.com/spec",
            (await PutJson($"/api/tasks/{Id(task)}", new { title = "Spec v2" })).AssertOk()
            .Json()
            .GetProperty("link")
            .GetString());
        Assert.Equal(
            "https://example.com/v3",
            (await PutJson(
                $"/api/tasks/{Id(task)}",
                new
                {
                    title = "Spec",
                    link = "https://example.com/v3",
                })).AssertOk()
            .Json()
            .GetProperty("link")
            .GetString());
        Assert.Equal(
            JsonValueKind.Null,
            (await PutJson(
                $"/api/tasks/{Id(task)}",
                new
                {
                    title = "Spec",
                    link = (string?)null,
                })).AssertOk()
            .Json()
            .GetProperty("link")
            .ValueKind);

        (await PostJson(
            "/api/tasks",
            new
            {
                title = "Bad",
                link = "javascript:alert(1)",
            })).AssertUnprocessableContent();
        (await PutJson(
            $"/api/tasks/{Id(task)}",
            new
            {
                title = "Bad",
                link = "not an address",
            })).AssertUnprocessableContent();
    }


    [Fact]
    public async Task InvalidValuesAreRefused()
    {
        await LoginAs();
        var task = await NewTask("Task");

        (await PostJson("/api/tasks", new { title = "" })).AssertUnprocessableContent();
        (await Move(task, null, "nope")).AssertUnprocessableContent();
        (await Move(task, null, "todo", [])).AssertUnprocessableContent();
        (await Move(task, 999, "in_progress")).AssertUnprocessableContent();
    }


    [Fact]
    public async Task EverythingStaysInItsWorkspace()
    {
        await LoginAs();
        var task = await NewTask("Private");
        var sprint = Id(await NewSprint());

        await SwitchTo("grace@tower.test");
        var own = await NewTask("Own");

        Assert.Equal(["Own"], await Titles());
        Assert.Equal(
            0,
            (await Get("/api/sprints")).AssertOk()
            .Json()
            .GetArrayLength());
        (await Move(task, null, "done")).AssertNotFound();
        (await Get($"/api/tasks/{Id(task)}/history")).AssertNotFound();
        (await Post($"/api/sprints/{sprint}/open")).AssertNotFound();
        (await Move(own, sprint, "todo")).AssertUnprocessableContent();
        (await Move(own, null, "todo", [Id(own), Id(task)])).AssertUnprocessableContent();
    }


    [Fact]
    public async Task SprintLinksChangeWhileTheSprintIsNotClosed()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        var sprint = Id(await NewSprint());

        var board = Id(
            (await PostJson(
                $"/api/sprints/{sprint}/links",
                new
                {
                    url = "https://team.atlassian.net/board",
                    label = "Board",
                })).AssertCreated()
            .Json());
        (await PostJson(
            $"/api/sprints/{sprint}/links",
            new
            {
                url = "https://figma.com/design/abc",
                label = "",
            })).AssertCreated();
        (await PostJson($"/api/sprints/{sprint}/links", new { url = "javascript:alert(1)" }))
            .AssertUnprocessableContent();
        (await PostJson($"/api/sprints/{sprint}/links", new { url = "ftp://files.example.com/spec" }))
            .AssertUnprocessableContent();
        (await PostJson("/api/sprints/999/links", new { url = "https://example.com" })).AssertNotFound();

        Assert.Equal(
            $$"""[{"id":{{board}},"url":"https://team.atlassian.net/board","label":"Board"},{"id":{{board + 1}},"url":"https://figma.com/design/abc","label":null}]""",
            (await FirstSprint()).GetProperty("links").GetRawText());

        (await PutJson(
            $"/api/sprints/links/{board}",
            new
            {
                url = "https://team.atlassian.net/board/2",
                label = "Board 2",
            })).AssertOk();
        (await Delete($"/api/sprints/links/{board + 1}")).AssertNoContent();
        Assert.Equal(
            $$"""[{"id":{{board}},"url":"https://team.atlassian.net/board/2","label":"Board 2"}]""",
            (await FirstSprint()).GetProperty("links").GetRawText());

        (await Post($"/api/sprints/{sprint}/open")).AssertOk();
        (await Post($"/api/sprints/{sprint}/close")).AssertOk();
        (await PostJson($"/api/sprints/{sprint}/links", new { url = "https://example.com" })).AssertConflict();
        (await PutJson($"/api/sprints/links/{board}", new { url = "https://example.com" })).AssertConflict();
        (await Delete($"/api/sprints/links/{board}")).AssertConflict();

        Assert.Equal(
            ["sprint.link_added", "sprint.link_added", "sprint.link_updated", "sprint.link_removed"],
            announced.Types.Where(type => type.StartsWith("sprint.link")));
        Assert.Equal(
            "Board 2",
            announced.PayloadOf(announced.Types.ToList().IndexOf("sprint.link_updated"))
                .GetProperty("link")
                .GetString());

        await SwitchTo("grace@tower.test");
        (await PutJson($"/api/sprints/links/{board}", new { url = "https://example.com" })).AssertNotFound();
        (await Get($"/api/sprints/links/{board}/icon")).AssertNotFound();
    }


    [Fact]
    public async Task SprintDocPagesChangeWhileTheSprintIsNotClosed()
    {
        var announced = await AnnouncedEvents.Listen();
        var ada = await LoginAs();
        var sprint = Id(await NewSprint());
        var guide = NewDocPage(ada, "Guide");
        var setup = NewDocPage(ada, "Setup", guide.Id);

        var link = (await PostJson($"/api/sprints/{sprint}/doc-pages", new { page = guide.Id })).AssertCreated();
        link.AssertJson(
            new
            {
                id = Id(link.Json()),
                page = guide.Id,
                title = "Guide",
            });
        (await PostJson($"/api/sprints/{sprint}/doc-pages", new { page = guide.Id })).AssertCreated()
            .AssertJson(
                new
                {
                    id = Id(link.Json()),
                    page = guide.Id,
                    title = "Guide",
                });
        (await PostJson($"/api/sprints/{sprint}/doc-pages", new { page = 999 })).AssertUnprocessableContent();
        (await PostJson("/api/sprints/999/doc-pages", new { page = guide.Id })).AssertNotFound();

        (await PostJson($"/api/sprints/{sprint}/doc-pages", new { page = setup.Id })).AssertCreated();
        guide.Title = "Team guide";
        guide.Save();
        Assert.Equal(
            ["Team guide", "Setup"],
            (await FirstSprint()).GetProperty("doc_pages")
            .EnumerateArray()
            .Select(page => page.GetProperty("title").GetString()));

        (await Post($"/api/sprints/{sprint}/open")).AssertOk();
        (await Post($"/api/sprints/{sprint}/close")).AssertOk();
        (await PostJson($"/api/sprints/{sprint}/doc-pages", new { page = guide.Id })).AssertConflict();
        (await Delete($"/api/sprints/doc-pages/{Id(link.Json())}")).AssertConflict();

        Assert.Equal(
            ["sprint.doc_page_added", "sprint.doc_page_added"],
            announced.Types.Where(type => type.StartsWith("sprint.doc_page")));

        await SwitchTo("grace@tower.test");
        (await Delete($"/api/sprints/doc-pages/{Id(link.Json())}")).AssertNotFound();
    }


    [Fact]
    public async Task RemovingASprintDocPageKeepsThePage()
    {
        var announced = await AnnouncedEvents.Listen();
        var ada = await LoginAs();
        var sprint = Id(await NewSprint());
        var guide = NewDocPage(ada, "Guide");
        var link = Id(
            (await PostJson($"/api/sprints/{sprint}/doc-pages", new { page = guide.Id })).AssertCreated().Json());

        (await Delete($"/api/sprints/doc-pages/{link}")).AssertNoContent();

        Assert.Equal(0, (await FirstSprint()).GetProperty("doc_pages").GetArrayLength());
        Assert.NotNull(DocPage.Find(guide.Id));
        Assert.Equal("Guide", announced.LastPayload.GetProperty("page").GetString());
    }


    [Fact]
    public async Task SprintDiagramsChangeWhileTheSprintIsNotClosed()
    {
        var announced = await AnnouncedEvents.Listen();
        var ada = await LoginAs();
        var sprint = Id(await NewSprint());
        var invoices = NewDiagram(ada, "Invoices");
        var payments = NewDiagram(ada, "Payments");

        var link = (await PostJson($"/api/sprints/{sprint}/diagrams", new { diagram = invoices.Id })).AssertCreated();
        link.AssertJson(
            new
            {
                id = Id(link.Json()),
                diagram = invoices.Id,
                title = "Invoices",
            });
        (await PostJson($"/api/sprints/{sprint}/diagrams", new { diagram = invoices.Id })).AssertCreated()
            .AssertJson(
                new
                {
                    id = Id(link.Json()),
                    diagram = invoices.Id,
                    title = "Invoices",
                });
        (await PostJson($"/api/sprints/{sprint}/diagrams", new { diagram = 999 })).AssertUnprocessableContent();
        (await PostJson("/api/sprints/999/diagrams", new { diagram = invoices.Id })).AssertNotFound();

        (await PostJson($"/api/sprints/{sprint}/diagrams", new { diagram = payments.Id })).AssertCreated();
        invoices.Title = "Invoice sending";
        invoices.Save();
        Assert.Equal(
            ["Invoice sending", "Payments"],
            (await FirstSprint()).GetProperty("diagrams")
            .EnumerateArray()
            .Select(diagram => diagram.GetProperty("title").GetString()));

        (await Post($"/api/sprints/{sprint}/open")).AssertOk();
        (await Post($"/api/sprints/{sprint}/close")).AssertOk();
        (await PostJson($"/api/sprints/{sprint}/diagrams", new { diagram = invoices.Id })).AssertConflict();
        (await Delete($"/api/sprints/diagrams/{Id(link.Json())}")).AssertConflict();

        Assert.Equal(
            ["sprint.diagram_added", "sprint.diagram_added"],
            announced.Types.Where(type => type.StartsWith("sprint.diagram")));

        await SwitchTo("grace@tower.test");
        (await Delete($"/api/sprints/diagrams/{Id(link.Json())}")).AssertNotFound();
        var own = Id(await NewSprint());
        (await PostJson($"/api/sprints/{own}/diagrams", new { diagram = invoices.Id })).AssertUnprocessableContent();
    }


    [Fact]
    public async Task RemovingASprintDiagramKeepsTheDiagram()
    {
        var announced = await AnnouncedEvents.Listen();
        var ada = await LoginAs();
        var sprint = Id(await NewSprint());
        var invoices = NewDiagram(ada, "Invoices");
        var link = Id(
            (await PostJson($"/api/sprints/{sprint}/diagrams", new { diagram = invoices.Id })).AssertCreated().Json());

        (await Delete($"/api/sprints/diagrams/{link}")).AssertNoContent();

        Assert.Equal(0, (await FirstSprint()).GetProperty("diagrams").GetArrayLength());
        Assert.NotNull(Diagram.Find(invoices.Id));
        Assert.Equal("Invoices", announced.LastPayload.GetProperty("diagram").GetString());
    }


    [Fact]
    public async Task DeletingADiagramUnlinksItFromItsSprints()
    {
        var ada = await LoginAs();
        var sprint = Id(await NewSprint());
        var invoices = NewDiagram(ada, "Invoices");
        (await PostJson($"/api/sprints/{sprint}/diagrams", new { diagram = invoices.Id })).AssertCreated();

        (await Delete($"/api/diagrams/{invoices.Id}")).AssertNoContent();

        Assert.Equal(0, (await FirstSprint()).GetProperty("diagrams").GetArrayLength());
    }


    [Fact]
    public async Task ANotesPreviewCreatesNothing()
    {
        await LoginAs();

        (await PostJson("/api/tasks/notes/preview", new { text = "\tsans tâche\nPréparer la démo\n\t- slides" }))
            .AssertOk()
            .AssertJson(
                new
                {
                    tasks = new[]
                    {
                        new
                        {
                            line = 2,
                            title = "Préparer la démo",
                            description = "- slides",
                        },
                    },
                    errors = new[]
                    {
                        new
                        {
                            line = 1,
                            error = "description_without_task",
                        },
                    },
                });
        Assert.Empty(await Titles());
    }


    [Fact]
    public async Task NotesCreateEveryTaskInOrderAtTheEndOfTheSprint()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        var sprint = Id(await NewSprint());
        await NewTask("Already there", sprint);

        var created = (await PostJson(
                "/api/tasks/notes",
                new
                {
                    text = "First\n\tdetails\n// ignored\nSecond",
                    sprint,
                })).AssertCreated()
            .Json()
            .EnumerateArray()
            .ToList();

        Assert.Equal(["First", "Second"], created.Select(task => task.GetProperty("title").GetString()));
        Assert.Equal(["details", ""], created.Select(task => task.GetProperty("description").GetString()));
        Assert.Equal([sprint, sprint], created.Select(task => task.GetProperty("sprint").GetInt64()));
        Assert.Equal(["todo", "todo"], created.Select(task => task.GetProperty("status").GetString()));
        Assert.Equal(["Already there", "First", "Second"], await Titles());
        Assert.Equal(
            ["user.logged_in", "sprint.created", "task.created", "task.created", "task.created"],
            announced.Types);
    }


    [Fact]
    public async Task NotesWithAnErrorOrWithoutTaskCreateNothing()
    {
        await LoginAs();

        var refused = (await PostJson("/api/tasks/notes", new { text = "Fine\n" + new string('t', 256) }))
            .AssertUnprocessableContent()
            .Json();
        Assert.Equal("Invalid notes", refused.GetProperty("error").GetString());
        Assert.Equal("""[{"line":2,"error":"title_too_long"}]""", refused.GetProperty("errors").GetRawText());

        (await PostJson("/api/tasks/notes", new { text = "// only a note" })).AssertUnprocessableContent();
        Assert.Empty(await Titles());
    }


    [Fact]
    public async Task NotesIntoAClosedSprintCreateNothing()
    {
        await LoginAs();
        var sprint = Id(await NewSprint());
        (await Post($"/api/sprints/{sprint}/open")).AssertOk();
        (await Post($"/api/sprints/{sprint}/close")).AssertOk();

        (await PostJson(
            "/api/tasks/notes",
            new
            {
                text = "Late",
                sprint,
            })).AssertUnprocessableContent();
        Assert.Empty(await Titles());
    }


    async Task<List<JsonElement>> Timeline(DateOnly from, DateOnly to) =>
    [
        .. (await Get($"/api/tasks/timeline?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}")).AssertOk()
        .Json()
        .EnumerateArray()
    ];


    static DateTimeConfiguration Dates => DateTimeConfiguration.Resolve();

    DateOnly Today => DateOnly.FromDateTime(Dates.Now().DateTime);


    [Fact]
    public async Task TheTimelineListsTheTasksWorkedOnDuringThePeriod()
    {
        await LoginAs();

        var done = await NewTask("Done this week");
        (await Move(done, null, "in_progress")).AssertOk();
        (await Move(done, null, "done")).AssertOk();
        await NewTask("Never started");
        var ongoing = await NewTask("Started last month");
        (await Move(ongoing, null, "in_review")).AssertOk();
        var old = await NewTask("Done long ago");
        (await Move(old, null, "done")).AssertOk();

        // Older than the history: placed by its creation and its completion only
        History.Delete()
            .Where("task", Id(old))
            .Execute();
        TaskModel.Update()
            .Set("created_at", Dates.ToUniversalTime(new DateTime(2026, 1, 5, 9, 0, 0)))
            .Set("done_at", Dates.ToUniversalTime(new DateTime(2026, 1, 20, 17, 0, 0)))
            .Where("id", Id(old))
            .Execute();
        History.Update()
            .Set("created_at", DateTime.UtcNow.AddDays(-40))
            .Where("task", Id(ongoing))
            .Execute();

        var entries = await Timeline(Today.AddDays(-7), Today);
        Assert.Equal(
            ["Started last month", "Done this week"],
            entries.Select(entry => entry.GetProperty("title").GetString()));
        Assert.Equal(0, entries[0].GetProperty("changes").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, entries[0].GetProperty("ended_at").ValueKind);
        Assert.Equal(
            [("todo", "in_progress"), ("in_progress", "done")],
            entries[1]
                .GetProperty("changes")
                .EnumerateArray()
                .Select(change => (change.GetProperty("from").GetString(), change.GetProperty("to").GetString())));
        Assert.Equal(JsonValueKind.String, entries[1].GetProperty("ended_at").ValueKind);

        var january = await Timeline(new DateOnly(2026, 1, 10), new DateOnly(2026, 1, 31));
        Assert.Equal(
            "Done long ago",
            Assert.Single(january)
                .GetProperty("title")
                .GetString());
        Assert.StartsWith("2026-01-05T09:00:00", january[0].GetProperty("started_at").GetString());
        Assert.StartsWith("2026-01-20T17:00:00", january[0].GetProperty("ended_at").GetString());
        Assert.Empty(await Timeline(new DateOnly(2026, 1, 21), new DateOnly(2026, 1, 31)));
    }


    [Fact]
    public async Task TheTimelineStartsATaskWhenItLeavesToDo()
    {
        await LoginAs();
        var waited = await NewTask("Waited in the backlog");
        TaskModel.Update()
            .Set("created_at", DateTime.UtcNow.AddDays(-20))
            .Where("id", Id(waited))
            .Execute();
        (await Move(waited, null, "in_progress")).AssertOk();

        var entry = Assert.Single(await Timeline(Today.AddDays(-30), Today));
        Assert.Equal("todo", entry.GetProperty("initial_category").GetString());
        Assert.Equal("in_progress", entry.GetProperty("status_category").GetString());
        Assert.StartsWith($"{Today:yyyy-MM-dd}", entry.GetProperty("started_at").GetString());
        Assert.StartsWith(
            $"{DateOnly.FromDateTime(Dates.Now().DateTime.AddDays(-20)):yyyy-MM-dd}",
            entry.GetProperty("created_at").GetString());
    }


    [Fact]
    public async Task TheTimelineStaysInItsWorkspaceAndValidatesThePeriod()
    {
        await LoginAs();
        (await Move(await NewTask("Mine"), null, "in_progress")).AssertOk();

        await SwitchTo("grace@tower.test");
        Assert.Empty(await Timeline(Today.AddDays(-1), Today));

        (await Get("/api/tasks/timeline?from=2026-11-30&to=2026-11-01")).AssertUnprocessableContent();
        (await Get("/api/tasks/timeline?from=2026-01-01&to=2026-06-01")).AssertUnprocessableContent();
        (await Get("/api/tasks/timeline?from=2026-02-30&to=2026-03-01")).AssertUnprocessableContent();
    }
}
