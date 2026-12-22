using System.Text.Json;
using System.Text.Json.Nodes;
using App.Domain.Integrations;
using App.Domain.Integrations.Jira;
using App.Models;
using Cube.Testing;
using Cube.Web.Http;
using Tests.Support;

namespace Tests.Controllers;

public sealed class JiraTest : TowerTestCase
{
    const string Site = FakeJira.Site;

    readonly FakeJira jira = new();


    public JiraTest() => MockHttp<JiraClient>(jira.Routes());


    async Task<JsonElement> Save(string email = "me@example.com")
    {
        var integration = (await PutJson(
                "/api/integrations/jira",
                new
                {
                    site = Site,
                    email,
                    token = "the-api-token",
                })).AssertOk()
            .Json();
        await AddProfile(FakeJira.Board);
        return integration;
    }


    async Task<long> AddProfile(long board, string? jql = null, string? name = null) =>
        (await PostJson(
            "/api/integrations/jira/profiles",
            new
            {
                board,
                jql,
                name,
            })).AssertCreated()
        .Json()
        .GetProperty("id")
        .GetInt64();


    async Task<List<JsonElement>> Profiles() =>
    [
        .. (await Get("/api/jira/profiles")).AssertOk()
        .Json()
        .GetProperty("profiles")
        .EnumerateArray()
    ];


    static Integration StoredIntegration() =>
        Integration.Select()
            .Where("type", IntegrationService.TypeJira)
            .First()!;


    static Task Sync() => Inject<JiraIssueSync>().Sync(StoredIntegration());


    static JiraIssue? Stored(string key) =>
        JiraIssue.Select()
            .Where("issue_key", key)
            .First();


    async Task<List<JsonElement>> Issues(Dictionary<string, object?>? query = null) =>
    [
        .. (await Get("/api/jira/issues", query ?? [])).AssertOk()
        .Json()
        .EnumerateArray()
    ];


    async Task<List<string>> Keys(Dictionary<string, object?>? query = null) =>
        [.. (await Issues(query)).Select(issue => issue.GetProperty("key").GetString()!)];


    async Task<Dictionary<string, JsonElement>> IssuesByKey() =>
        (await Issues()).ToDictionary(issue => issue.GetProperty("key").GetString()!);


    // Newest first, without the login lines
    async Task<List<JsonElement>> History() =>
    [
        .. (await Get("/api/history")).AssertOk()
        .Json()
        .EnumerateArray()
        .Where(line => line.GetProperty("type").GetString() != "user.logged_in")
    ];


    async Task<List<string>> HistoryTypes() =>
        [.. (await History()).Select(line => line.GetProperty("type").GetString()!)];


    async Task<JsonElement> DetailsOf(string type) =>
        JsonDocument.Parse(
                (await History()).First(line => line.GetProperty("type").GetString() == type)
                .GetProperty("details")
                .GetString()!)
            .RootElement;


    static JsonObject Fields(params (string Name, JsonNode? Value)[] fields)
    {
        var all = new JsonObject();
        foreach (var (name, value) in fields)
            all[name] = value;

        return all;
    }


    static JsonObject Sprint(long id, string name, string state) =>
        new()
        {
            ["id"] = id,
            ["name"] = name,
            ["state"] = state,
        };


    static JsonObject Named(string name) => new() { ["name"] = name };


    [Fact]
    public async Task TheTokenIsEncryptedAndOnlyJiraCloudIsAccepted()
    {
        await LoginAs();
        var body = await Save();

        Assert.DoesNotContain("the-api-token", body.GetRawText());
        Assert.DoesNotContain("the-api-token", StoredIntegration().Credentials);
        Assert.Equal(
            Site,
            (await Get("/api/integrations/jira")).AssertOk()
            .Json()
            .GetProperty("site")
            .GetString());

        (await PutJson(
            "/api/integrations/jira",
            new
            {
                site = "https://evil.example.com",
                email = "me@example.com",
                token = "x",
            })).AssertUnprocessableContent();
        (await PutJson(
            "/api/integrations/jira",
            new
            {
                site = "http://team.atlassian.net",
                email = "me@example.com",
                token = "x",
            })).AssertUnprocessableContent();
    }


    [Fact]
    public async Task TheIssuesAreReadPageByPageAndTranslated()
    {
        await LoginAs();
        await Save();
        jira.Issue("100", "PLAT-1", Fields(("priority", null)));
        jira.Issue(
            "101",
            "PLAT-2",
            Fields(("status", FakeJira.Status("22")), ("sprint", Sprint(5, "Sprint 12", "active"))));
        jira.Assigned = ["PLAT-1", "PLAT-2"];

        await Sync();

        Assert.Equal(["PLAT-1", "PLAT-2"], (await Keys()).Order());
        var second = Stored("PLAT-2")!;
        Assert.Equal(("in_progress", "In Review", "22"), (second.StatusCategory, second.Status, second.StatusId));
        Assert.Equal(("5", "Sprint 12", "active"), (second.SprintId, second.SprintName, second.SprintState));
        Assert.Null(Stored("PLAT-1")!.SprintId);
        Assert.Equal($"{Site}/browse/PLAT-2", second.Url);
        Assert.Null(Stored("PLAT-1")!.Priority);

        var columns = (await Profiles())[0].GetProperty("columns");
        Assert.Equal(
            ["Backlog", "In Progress", "Review", "Done"],
            columns.EnumerateArray().Select(column => column.GetProperty("name").GetString()));
        Assert.Equal("""["22","23"]""", columns[2].GetProperty("statuses").GetRawText());
    }


    [Fact]
    public async Task AnotherBoardStartsFromANewReference()
    {
        await LoginAs();
        await Save();
        jira.Issue("100", "PLAT-1");
        jira.Assigned = ["PLAT-1"];
        await Sync();
        var profile = (await Profiles())[0].GetProperty("id").GetInt64();

        (await PutJson($"/api/integrations/jira/profiles/{profile}", new { board = 8 })).AssertOk();
        Assert.Empty(await Issues());
        Assert.Equal(0, (await Profiles())[0].GetProperty("columns").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, (await Profiles())[0].GetProperty("board_name").ValueKind);
        Assert.Empty(await HistoryTypes());

        await Sync();
        Assert.Equal("Jira does not know the board 8", StoredIntegration().LastError);
    }


    [Fact]
    public async Task AnotherSiteForgetsTheProfilesAnotherAccountKeepsThem()
    {
        await LoginAs();
        await Save();
        jira.Issue("100", "PLAT-1");
        jira.Assigned = ["PLAT-1"];
        await Sync();

        (await PutJson(
            "/api/integrations/jira",
            new
            {
                site = Site,
                email = "other@example.com",
            })).AssertOk();
        Assert.Empty(await Issues());
        Assert.Single(await Profiles());

        (await PutJson(
            "/api/integrations/jira",
            new
            {
                site = "https://other-team.atlassian.net",
                email = "other@example.com",
            })).AssertOk();
        Assert.Empty(await Profiles());
    }


    [Fact]
    public async Task TheFirstSyncIsTheReferenceThenTheDifferencesAreLogged()
    {
        await LoginAs();
        await Save();
        jira.Issue("100", "PLAT-1");
        jira.Assigned = ["PLAT-1"];

        await Sync();
        Assert.Empty(await HistoryTypes());

        jira.Issue("100", "PLAT-1", Fields(("summary", "Renamed")));
        jira.Issue("101", "PLAT-2");
        jira.Assigned = ["PLAT-1", "PLAT-2"];
        await Sync();
        Assert.Equal(["jira.issue.assigned", "jira.issue.updated"], (await HistoryTypes()).Order());

        jira.Issue("100", "PLAT-1", Fields(("status", FakeJira.Status("31"))));
        jira.Assigned = ["PLAT-2"];
        await Sync();
        Assert.Equal("jira.issue.done", (await HistoryTypes())[0]);
        Assert.Null(Stored("PLAT-1"));

        jira.Assigned = [];
        await Sync();
        Assert.Equal("jira.issue.unassigned", (await HistoryTypes())[0]);
    }


    [Fact]
    public async Task EachChangeIsAPreciseEventSentToTheDevices()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        await Save();
        jira.Issue("100", "PLAT-1");
        jira.Assigned = ["PLAT-1"];
        await Sync();

        jira.Issue(
            "100",
            "PLAT-1",
            Fields(
                ("status", FakeJira.Status("22")),
                ("priority", Named("High")),
                ("sprint", Sprint(5, "Sprint 12", "active"))));
        await Sync();

        string[] expected = ["jira.issue.priority_changed", "jira.issue.sprint_changed", "jira.issue.status_changed"];
        Assert.Equal(expected, (await HistoryTypes()).Order());
        Assert.Equal(
            """{"source":"jira","key":"PLAT-1","summary":"Issue PLAT-1","url":"https://team.atlassian.net/browse/PLAT-1","from":"To Do","to":"In Review","from_category":"todo","to_category":"in_progress"}""",
            (await DetailsOf("jira.issue.status_changed")).GetRawText());
        var sprint = await DetailsOf("jira.issue.sprint_changed");
        Assert.Equal(
            (JsonValueKind.Null, "Sprint 12"),
            (sprint.GetProperty("from").ValueKind, sprint.GetProperty("to").GetString()));
        Assert.Equal(
            expected,
            announced.Types.Where(type => type.StartsWith("jira.", StringComparison.Ordinal)).Order());
    }


    [Fact]
    public async Task TheWholeBoardIsShownButOnlyTheIssuesOfTheAccountAreAnnounced()
    {
        await LoginAs();
        await Save();
        jira.Issue("100", "PLAT-1");
        jira.Issue("101", "PLAT-2", Fields(("assignee", FakeJira.Bob)));
        jira.Issue("102", "PLAT-3", Fields(("assignee", null)));
        jira.Assigned = ["PLAT-1", "PLAT-2", "PLAT-3"];
        await Sync();

        Assert.Equal(
            "me-123",
            (await Get("/api/jira/profiles")).AssertOk()
            .Json()
            .GetProperty("account_id")
            .GetString());
        var issues = await IssuesByKey();
        Assert.Equal(
            ("me-123", "Alice", "https://avatars.example/alice.png"),
            (issues["PLAT-1"].GetProperty("assignee_id").GetString(),
                issues["PLAT-1"].GetProperty("assignee_name").GetString(),
                issues["PLAT-1"].GetProperty("assignee_avatar").GetString()));
        Assert.Equal("Bob", issues["PLAT-2"].GetProperty("assignee_name").GetString());
        Assert.Equal(JsonValueKind.Null, issues["PLAT-3"].GetProperty("assignee_id").ValueKind);

        jira.Issue(
            "101",
            "PLAT-2",
            Fields(("assignee", FakeJira.Bob), ("status", FakeJira.Status("22")), ("summary", "Changed by Bob")));
        jira.Issue("102", "PLAT-3", Fields(("assignee", FakeJira.Me)));
        jira.Issue("100", "PLAT-1", Fields(("assignee", FakeJira.Bob)));
        await Sync();

        Assert.Equal(["jira.issue.assigned", "jira.issue.unassigned"], (await HistoryTypes()).Order());
        var unassigned = await DetailsOf("jira.issue.unassigned");
        Assert.Equal(
            ("PLAT-1", "Bob"),
            (unassigned.GetProperty("key").GetString(), unassigned.GetProperty("assignee").GetString()));

        jira.Assigned = ["PLAT-1", "PLAT-3"];
        await Sync();
        Assert.Equal(2, (await HistoryTypes()).Count);
        Assert.Null(Stored("PLAT-2"));
    }


    [Fact]
    public async Task TheIssuesAreFilteredByAccountAndCategory()
    {
        await LoginAs();
        await Save();
        jira.Issue("100", "PLAT-1");
        jira.Issue("101", "PLAT-2", Fields(("status", FakeJira.Status("21"))));
        jira.Issue("102", "PLAT-3", Fields(("assignee", FakeJira.Bob), ("status", FakeJira.Status("21"))));
        jira.Assigned = ["PLAT-1", "PLAT-2", "PLAT-3"];
        await Sync();

        Assert.Equal(["PLAT-1", "PLAT-2", "PLAT-3"], (await Keys()).Order());
        Assert.Equal(["PLAT-1", "PLAT-2"], (await Keys(new() { ["mine"] = "true" })).Order());
        Assert.Equal(["PLAT-2", "PLAT-3"], (await Keys(new() { ["status_category"] = "in_progress" })).Order());
        Assert.Equal(
            ["PLAT-2"],
            await Keys(
                new()
                {
                    ["mine"] = "true",
                    ["status_category"] = "in_progress",
                }));
        (await Get("/api/jira/issues", new Dictionary<string, object?> { ["status_category"] = "closed" }))
            .AssertUnprocessableContent();
    }


    [Fact]
    public async Task TheLastColumnOfTheBoardIsDone()
    {
        await LoginAs();
        await Save();
        jira.Issue("100", "PLAT-1");
        jira.Assigned = ["PLAT-1"];
        await Sync();
        Assert.Contains("status NOT IN (31, 32)", jira.LastJql);

        jira.Issue("100", "PLAT-1", Fields(("status", FakeJira.Status("32"))));
        jira.Assigned = [];
        await Sync();

        Assert.Equal(["jira.issue.done"], await HistoryTypes());
        Assert.Equal("Fix", (await DetailsOf("jira.issue.done")).GetProperty("status").GetString());
    }


    [Fact]
    public async Task TheFirstSyncKnowingTheAccountIsANewReference()
    {
        await LoginAs();
        await Save();
        jira.Issue("100", "PLAT-1");
        jira.Assigned = ["PLAT-1"];
        await Sync();

        var integration = StoredIntegration();
        integration.Settings = integration.SettingValues.Where(setting => setting.Key != "account").ToDictionary();
        await integration.SaveAsync();
        var row = Stored("PLAT-1")!;
        row.AssigneeId = null;
        await row.SaveAsync();

        await Sync();
        Assert.Empty(await HistoryTypes());
    }


    [Fact]
    public async Task AnIssueWithATaskIsKeptOffTheBoard()
    {
        await LoginAs();
        await Save();
        jira.Issue("100", "PLAT-1");
        jira.Assigned = ["PLAT-1"];
        await Sync();

        var issue = Stored("PLAT-1")!;
        var task = (await PostJson($"/api/jira/issues/{issue.Id}/task")).AssertCreated().Json();
        Assert.Equal(issue.Id, task.GetProperty("jira_issue").GetInt64());
        Assert.Equal("PLAT-1", task.GetProperty("jira_key").GetString());
        Assert.Equal(
            "PLAT-1",
            (await Get("/api/tasks")).AssertOk()
            .Json()[0]
            .GetProperty("jira_key")
            .GetString());
        Assert.Equal("PLAT-1 Issue PLAT-1", task.GetProperty("title").GetString());
        (await PostJson($"/api/jira/issues/{issue.Id}/task")).AssertConflict();

        jira.Issue("100", "PLAT-1", Fields(("status", FakeJira.Status("31"))));
        jira.Assigned = [];
        await Sync();

        var kept = Stored("PLAT-1")!;
        Assert.Equal((false, "done"), (kept.Tracked, kept.StatusCategory));
        Assert.Equal(kept.Id, TaskModel.Find(task.GetProperty("id").GetInt64())!.JiraIssue);
    }


    [Fact]
    public async Task SubtasksAreStoredUnderTheirParentAndLeaveWithIt()
    {
        await LoginAs();
        await Save();
        jira.Issue(
            "100",
            "PLAT-1",
            Fields(
                ("sprint", Sprint(7, "Sprint 7", "active")),
                ("subtasks",
                    new JsonArray(FakeJira.Subtask("200", "PLAT-10", "21"), FakeJira.Subtask("201", "PLAT-11", "31"))),
                ("assignee", FakeJira.Bob)));
        jira.SubtaskAssignees = new() { ["200"] = FakeJira.Me };
        jira.Assigned = ["PLAT-1"];
        await Sync();
        await Sync();

        var parent = Stored("PLAT-1")!;
        var issues = await IssuesByKey();
        Assert.Equal(3, issues.Count);
        var first = issues["PLAT-10"];
        Assert.Equal(
            (parent.Id, "Sprint 7", "Platform", "In Progress", "me-123"),
            (first.GetProperty("parent").GetInt64(), first.GetProperty("sprint_name").GetString(),
                first.GetProperty("project").GetString(), first.GetProperty("status").GetString(),
                first.GetProperty("assignee_id").GetString()));
        Assert.Equal(
            ("done", JsonValueKind.Null),
            (issues["PLAT-11"].GetProperty("status_category").GetString(),
                issues["PLAT-11"].GetProperty("assignee_id").ValueKind));
        Assert.Equal(JsonValueKind.Null, issues["PLAT-1"].GetProperty("parent").ValueKind);
        Assert.Equal(["PLAT-10"], await Keys(new() { ["mine"] = "1" }));
        Assert.Empty(await HistoryTypes());

        // Read alone, a subtask has its own sprint: the transition only takes its status, and a subtask is never announced
        jira.Issue("200", "PLAT-10", Fields(("sprint", Sprint(9, "Other", "future")), ("assignee", FakeJira.Bob)));
        (await PostJson(
            $"/api/jira/issues/{first.GetProperty("id").GetInt64()}/transitions",
            new { transition = "22" })).AssertOk();
        var moved = Stored("PLAT-10")!;
        Assert.Equal(("In Review", "Sprint 7", "me-123"), (moved.Status, moved.SprintName, moved.AssigneeId));
        Assert.Empty(await HistoryTypes());

        var task = (await PostJson($"/api/jira/issues/{issues["PLAT-11"].GetProperty("id").GetInt64()}/task"))
            .AssertCreated()
            .Json();
        jira.Assigned = [];
        await Sync();

        Assert.Null(StoredIntegration().LastError);
        Assert.Null(Stored("PLAT-1"));
        Assert.Null(Stored("PLAT-10"));
        var kept = Stored("PLAT-11")!;
        Assert.Equal((false, (long?)null), (kept.Tracked, kept.Parent));
        Assert.Equal(kept.Id, TaskModel.Find(task.GetProperty("id").GetInt64())!.JiraIssue);
    }


    [Fact]
    public async Task AFailureKeepsTheStoredStateAndReportsTheError()
    {
        await LoginAs();
        await Save();
        jira.Issue("100", "PLAT-1");
        jira.Assigned = ["PLAT-1"];
        await Sync();

        jira.SearchStatus = 401;
        await Sync();

        Assert.Equal("Jira answered 401 on /rest/agile/1.0/board/7/issue", StoredIntegration().LastError);
        Assert.NotNull(Stored("PLAT-1"));
        var synced = (await PostJson("/api/integrations/jira/sync")).AssertOk().Json();
        Assert.Equal(
            "Jira answered 401 on /rest/agile/1.0/board/7/issue",
            synced.GetProperty("last_error").GetString());
    }


    [Fact]
    public async Task TheTransitionsAreListedAndApplied()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        await Save();
        jira.Issue("100", "PLAT-1");
        jira.Assigned = ["PLAT-1"];
        await Sync();
        var id = Stored("PLAT-1")!.Id;

        var transitions = (await Get($"/api/jira/issues/{id}/transitions")).AssertOk()
            .Json()
            .EnumerateArray()
            .ToList();
        Assert.Equal(
            ["11", "21", "22", "23", "31", "32"],
            transitions.Select(transition => transition.GetProperty("status_id").GetString()));
        Assert.Equal(
            ["todo", "in_progress", "in_progress", "in_progress", "done", "in_progress"],
            transitions.Select(transition => transition.GetProperty("status_category").GetString()));

        var moved = (await PostJson($"/api/jira/issues/{id}/transitions", new { transition = "22" })).AssertOk().Json();
        Assert.Equal(
            ("In Review", "in_progress"),
            (moved.GetProperty("status").GetString(), moved.GetProperty("status_category").GetString()));
        var newest = (await History())[0];
        Assert.Equal(
            ("jira.issue.status_changed", "user"),
            (newest.GetProperty("type").GetString(), newest.GetProperty("origin").GetString()));
        Assert.Equal(
            ["jira.issue.status_changed"],
            announced.Types.Where(type => type.StartsWith("jira.", StringComparison.Ordinal)));

        await Sync();
        Assert.Single(await HistoryTypes());

        jira.Refusal = new JsonObject
        {
            ["errorMessages"] = new JsonArray(),
            ["errors"] = new JsonObject { ["resolution"] = "Resolution is required." },
        };
        (await PostJson($"/api/jira/issues/{id}/transitions", new { transition = "31" })).AssertUnprocessableContent()
            .AssertJson(new { error = "Resolution is required." });
        Assert.Equal("In Review", Stored("PLAT-1")!.Status);
        (await PostJson($"/api/jira/issues/{id}/transitions", new { transition = "next" }))
            .AssertUnprocessableContent();
    }


    [Fact]
    public async Task ADiscussionSendsTheIssueReadFromJira()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        await Save();
        jira.Issue("100", "PLAT-1", Fields(("labels", new JsonArray("backend"))));
        jira.Assigned = ["PLAT-1"];
        await Sync();
        var id = Stored("PLAT-1")!.Id;

        jira.Issue(
            "100",
            "PLAT-1",
            Fields(("summary", "Changed in Jira since the sync"), ("labels", new JsonArray("backend"))));
        (await PostJson($"/api/jira/issues/{id}/discuss")).AssertNoContent();

        Assert.Equal("ai.discuss", announced.Types[^1]);
        var payload = announced.LastPayload;
        Assert.Equal(
            ("jira", "Changed in Jira since the sync"),
            (payload.GetProperty("source").GetString(), payload.GetProperty("summary").GetString()));
        Assert.Equal("h2. Context\nThe description of PLAT-1", payload.GetProperty("description").GetString());
        Assert.Equal("""["backend"]""", payload.GetProperty("labels").GetRawText());
        Assert.Equal(
            """[{"author":"Bob","created":"2026-11-10T10:00:00.000+0100","body":"First remark"}]""",
            payload.GetProperty("comments").GetRawText());
        Assert.Equal(0, payload.GetProperty("attachments").GetArrayLength());

        jira.Issues.Remove("PLAT-1");
        (await PostJson($"/api/jira/issues/{id}/discuss")).AssertNotFound();
    }


    [Fact]
    public async Task AnIssueIsReadByItsKeyWithItsAttachments()
    {
        await LoginAs();
        await Save();
        jira.Issue(
            "100",
            "PLAT-9",
            Fields(
                ("labels", new JsonArray("billing")),
                ("attachment", new JsonArray(FakeJira.Attachment("501"), FakeJira.Attachment("502")))));

        var read = (await Get("/api/jira/issues/plat-9")).AssertOk().Json();
        Assert.Equal(
            ("PLAT-9", "h2. Context\nThe description of PLAT-9"),
            (read.GetProperty("key").GetString(), read.GetProperty("description").GetString()));
        Assert.Equal("""["billing"]""", read.GetProperty("labels").GetRawText());
        var attachments = read.GetProperty("attachments")
            .EnumerateArray()
            .ToList();
        Assert.Equal(
            ["mockup.png", "notes.txt"],
            attachments.Select(attachment => attachment.GetProperty("filename").GetString()));
        Assert.Equal(
            ("501", "image/png", 4L, "Bob"),
            (attachments[0].GetProperty("id").GetString(), attachments[0].GetProperty("mime_type").GetString(),
                attachments[0].GetProperty("size").GetInt64(), attachments[0].GetProperty("author").GetString()));
        Assert.Null(Stored("PLAT-9"));

        (await Get("/api/jira/issues/PLAT-404")).AssertNotFound();
    }


    [Fact]
    public async Task AnAttachmentIsDownloadedUnderTheSizeLimit()
    {
        await LoginAs();
        await Save();

        var downloaded = (await Get("/api/jira/attachments/502")).AssertOk().AssertHeader("Content-Type", "text/plain");
        Assert.Equal("Hello there", downloaded.Body);
        Assert.Contains("sandbox", downloaded.Header("Content-Security-Policy"));
        Assert.Contains("notes.txt", downloaded.Header("Content-Disposition"));
        (await Get("/api/jira/attachments/503")).AssertStatus(StatusCode.ContentTooLarge);
        (await Get("/api/jira/attachments/999")).AssertNotFound();
    }


    [Fact]
    public async Task WithoutIntegrationThereIsNothingToRead()
    {
        await LoginAs();

        (await Get("/api/jira/issues/PLAT-1")).AssertNotFound();
        (await Get("/api/jira/attachments/501")).AssertNotFound();
        (await Get(
            "/api/jira/worked-issues",
            new Dictionary<string, object?>
            {
                ["from"] = "2026-11-01",
                ["to"] = "2026-11-30",
            })).AssertNotFound();
        Assert.Empty(await Keys(new() { ["mine"] = "true" }));
    }


    [Fact]
    public async Task TheIssuesStayInTheirWorkspace()
    {
        await LoginAs();
        await Save();
        jira.Issue("100", "PLAT-1");
        jira.Assigned = ["PLAT-1"];
        await Sync();
        var id = Stored("PLAT-1")!.Id;

        (await Post("/api/auth/logout")).AssertNoContent();
        await LoginAs("bob@tower.test");

        Assert.Empty(await Issues());
        (await Get($"/api/jira/issues/{id}/transitions")).AssertNotFound();
        (await PostJson($"/api/jira/issues/{id}/transitions", new { transition = "22" })).AssertNotFound();
        (await PostJson($"/api/jira/issues/{id}/task")).AssertNotFound();
        (await PostJson($"/api/jira/issues/{id}/discuss")).AssertNotFound();
        (await Get("/api/integrations/jira")).AssertNotFound();
    }


    [Fact]
    public async Task DeletingTheIntegrationUnlinksTheTasks()
    {
        await LoginAs();
        await Save();
        jira.Issue("100", "PLAT-1");
        jira.Assigned = ["PLAT-1"];
        await Sync();
        var task = (await PostJson($"/api/jira/issues/{Stored("PLAT-1")!.Id}/task")).AssertCreated().Json();

        (await Delete("/api/integrations/jira")).AssertNoContent();

        Assert.Null(Stored("PLAT-1"));
        Assert.Null(TaskModel.Find(task.GetProperty("id").GetInt64())!.JiraIssue);
        Assert.Equal(0, JiraProfile.Select().Count());
        (await Delete("/api/integrations/jira")).AssertNotFound();
    }


    [Fact]
    public async Task TheProfilesAreManagedInTheirWorkspaceAndValidated()
    {
        await LoginAs();
        (await PostJson("/api/integrations/jira/profiles", new { board = FakeJira.Board })).AssertNotFound();
        (await PutJson(
            "/api/integrations/jira",
            new
            {
                site = Site,
                email = "me@example.com",
                token = "the-api-token",
            })).AssertOk();

        var id = await AddProfile(FakeJira.Board, "  component = Billing  ", "  Billing  ");
        var profile = (await Profiles())[0];
        Assert.Equal(
            ("Billing", FakeJira.Board, "component = Billing"),
            (profile.GetProperty("name").GetString(), profile.GetProperty("board").GetInt64(),
                profile.GetProperty("jql").GetString()));

        var updated = (await PutJson(
                $"/api/integrations/jira/profiles/{id}",
                new
                {
                    board = FakeJira.Board,
                    name = "",
                    jql = "",
                })).AssertOk()
            .Json();
        Assert.Equal(
            (JsonValueKind.Null, JsonValueKind.Null),
            (updated.GetProperty("name").ValueKind, updated.GetProperty("jql").ValueKind));

        (await PostJson("/api/integrations/jira/profiles", new { board = 0 })).AssertUnprocessableContent();
        (await PostJson(
            "/api/integrations/jira/profiles",
            new
            {
                board = FakeJira.Board,
                jql = "project = PLAT order  by created",
            })).AssertUnprocessableContent();
        (await PostJson(
            "/api/integrations/jira/profiles",
            new
            {
                board = FakeJira.Board,
                name = new string('x', 101),
            })).AssertUnprocessableContent();

        (await Post("/api/auth/logout")).AssertNoContent();
        await LoginAs("bob@tower.test");
        Assert.Empty(await Profiles());
        (await PutJson($"/api/integrations/jira/profiles/{id}", new { board = FakeJira.Board })).AssertNotFound();
        (await Delete($"/api/integrations/jira/profiles/{id}")).AssertNotFound();
        Assert.NotNull(JiraProfile.Find(id));
    }


    [Fact]
    public async Task AnIssueOnTwoProfilesIsStoredOnceAndFilteredByProfile()
    {
        await LoginAs();
        await Save();
        var second = await AddProfile(FakeJira.SecondBoard, "component = Billing");
        var first = (await Profiles())[0].GetProperty("id").GetInt64();
        jira.Issue("100", "PLAT-1");
        jira.Issue("101", "PLAT-2");
        jira.Assigned = ["PLAT-1"];
        jira.OnSecondBoard = ["PLAT-1", "PLAT-2"];

        await Sync();

        Assert.Null(StoredIntegration().LastError);
        Assert.StartsWith("(component = Billing) AND statusCategory != Done", jira.LastJql);
        Assert.Equal(
            ["Board 7", "Board 9"],
            (await Profiles()).Select(profile => profile.GetProperty("board_name").GetString()));
        var profiles = (await IssuesByKey()).ToDictionary(
            issue => issue.Key,
            issue => issue.Value.GetProperty("profiles")
                .EnumerateArray()
                .Select(profile => profile.GetInt64())
                .Order()
                .ToList());
        Assert.Equal(new[] { first, second }.Order(), profiles["PLAT-1"]);
        Assert.Equal([second], profiles["PLAT-2"]);
        Assert.Equal(["PLAT-1"], await Keys(new() { ["profile"] = first.ToString() }));
        Assert.Equal(["PLAT-1", "PLAT-2"], (await Keys(new() { ["profile"] = second.ToString() })).Order());

        jira.OnSecondBoard = ["PLAT-2"];
        await Sync();
        Assert.Empty(await HistoryTypes());
        Assert.Equal(
            [first],
            (await IssuesByKey())["PLAT-1"]
            .GetProperty("profiles")
            .EnumerateArray()
            .Select(profile => profile.GetInt64()));

        jira.Issue("100", "PLAT-1", Fields(("status", FakeJira.Status("31"))));
        jira.Assigned = [];
        await Sync();
        Assert.Equal(["jira.issue.done"], await HistoryTypes());
    }


    [Fact]
    public async Task ANewProfileIsItsOwnReference()
    {
        await LoginAs();
        await Save();
        jira.Issue("100", "PLAT-1");
        jira.Assigned = ["PLAT-1"];
        await Sync();

        await AddProfile(FakeJira.SecondBoard);
        jira.Issue("101", "PLAT-2");
        jira.OnSecondBoard = ["PLAT-2"];
        await Sync();
        Assert.Empty(await HistoryTypes());

        jira.Issue("102", "PLAT-3");
        jira.OnSecondBoard = ["PLAT-2", "PLAT-3"];
        await Sync();
        Assert.Equal(["jira.issue.assigned"], await HistoryTypes());
    }


    [Fact]
    public async Task DeletingAProfileForgetsOnlyTheIssuesNoOtherProfileShows()
    {
        await LoginAs();
        await Save();
        var second = await AddProfile(FakeJira.SecondBoard);
        jira.Issue("100", "PLAT-1");
        jira.Issue("101", "PLAT-2");
        jira.Issue("102", "PLAT-3");
        jira.Assigned = ["PLAT-1"];
        jira.OnSecondBoard = ["PLAT-1", "PLAT-2", "PLAT-3"];
        await Sync();
        var task = (await PostJson($"/api/jira/issues/{Stored("PLAT-3")!.Id}/task")).AssertCreated().Json();

        (await Delete($"/api/integrations/jira/profiles/{second}")).AssertNoContent();

        Assert.Equal(
            ["PLAT-1"],
            (await Issues()).Where(issue => issue.GetProperty("tracked").GetBoolean())
            .Select(issue => issue.GetProperty("key").GetString()));
        Assert.Null(Stored("PLAT-2"));
        var kept = Stored("PLAT-3")!;
        Assert.Equal((false, kept.Id), (kept.Tracked, TaskModel.Find(task.GetProperty("id").GetInt64())!.JiraIssue));
        Assert.Null(JiraProfile.Find(second));

        await Sync();
        Assert.Equal(["task.created"], await HistoryTypes());
    }


    [Fact]
    public async Task ASubtaskListedOnItsOwnIsStoredOnceUnderItsParent()
    {
        await LoginAs();
        await Save();
        jira.Issue("200", "PLAT-10", Fields(("issuetype", Named("Sub-task"))));
        jira.Issue("100", "PLAT-1", Fields(("subtasks", new JsonArray(FakeJira.Subtask("200", "PLAT-10", "21")))));
        jira.Assigned = ["PLAT-10", "PLAT-1"];

        await Sync();
        await Sync();

        Assert.Null(StoredIntegration().LastError);
        Assert.Equal(
            1,
            JiraIssue.Select()
                .Where("external_id", "200")
                .Count());
        Assert.Equal(Stored("PLAT-1")!.Id, Stored("PLAT-10")!.Parent);
        Assert.Empty(await HistoryTypes());
    }


    [Fact]
    public async Task ATaskGoesToTheActiveSprintWhenThereIsOnlyOne()
    {
        await LoginAs();
        await Save();
        jira.Issue("100", "PLAT-1");
        jira.Issue("101", "PLAT-2");
        jira.Issue("102", "PLAT-3");
        jira.Assigned = ["PLAT-1", "PLAT-2", "PLAT-3"];
        await Sync();

        async Task<JsonElement> CreateTask(string key) =>
            (await PostJson($"/api/jira/issues/{Stored(key)!.Id}/task")).AssertCreated()
            .Json()
            .GetProperty("sprint");

        async Task<long> OpenSprint(string name)
        {
            var sprint = (await PostJson("/api/sprints", new { name })).AssertCreated()
                .Json()
                .GetProperty("id")
                .GetInt64();
            (await Post($"/api/sprints/{sprint}/open")).AssertOk();
            return sprint;
        }

        Assert.Equal(JsonValueKind.Null, (await CreateTask("PLAT-1")).ValueKind);

        var sprint = await OpenSprint("Sprint 1");
        Assert.Equal(sprint, (await CreateTask("PLAT-2")).GetInt64());

        await OpenSprint("Sprint 2");
        Assert.Equal(JsonValueKind.Null, (await CreateTask("PLAT-3")).ValueKind);
    }


    [Fact]
    public async Task ASubtaskStillListedOnItsOwnOutlivesItsParent()
    {
        await LoginAs();
        await Save();
        jira.Issue("200", "PLAT-10", Fields(("issuetype", Named("Sub-task"))));
        jira.Issue("100", "PLAT-1", Fields(("subtasks", new JsonArray(FakeJira.Subtask("200", "PLAT-10", "21")))));
        jira.Assigned = ["PLAT-10", "PLAT-1"];
        await Sync();

        jira.Assigned = ["PLAT-10"];
        await Sync();

        Assert.Null(StoredIntegration().LastError);
        Assert.Null(Stored("PLAT-1"));
        Assert.Null(Stored("PLAT-10")!.Parent);
    }


    static readonly Dictionary<string, object?> November = new()
    {
        ["from"] = "2026-11-01",
        ["to"] = "2026-11-30",
    };


    [Fact]
    public async Task TheWorkedIssuesAreReadFromJiraWithoutThoseOfATask()
    {
        await LoginAs();
        await Save();
        jira.Issue("100", "PLAT-1");
        jira.Assigned = ["PLAT-1"];
        await Sync();
        (await PostJson($"/api/jira/issues/{Stored("PLAT-1")!.Id}/task")).AssertCreated();

        var done = jira.Issue(
            "200",
            "OPS-2",
            Fields(
                ("status", FakeJira.Status("31")),
                ("created", "2026-09-01T10:00:00.000+0200"),
                ("resolutiondate", "2026-11-12T16:00:00.000+0100")));
        done["changelog"] = new JsonObject
        {
            ["histories"] = new JsonArray(
                FakeJira.StatusChange("2026-11-12T16:00:00.000+0100", "21", "31"),
                new JsonObject
                {
                    ["created"] = "2026-11-10T09:00:00.000+0100",
                    ["items"] = new JsonArray(
                        new JsonObject
                        {
                            ["field"] = "assignee",
                            ["toString"] = "Alice",
                        }),
                },
                FakeJira.StatusChange("2026-10-20T09:00:00.000+0200", "11", "21")),
        };
        jira.Issue(
            "300",
            "OPS-3",
            Fields(("status", FakeJira.Status("21")), ("created", "2026-11-05T08:00:00.000+0100")));
        jira.Worked = ["PLAT-1", "OPS-2", "OPS-3"];

        var worked = (await Get("/api/jira/worked-issues", November)).AssertOk().Json();
        Assert.Contains("assignee WAS currentUser() DURING (\"2026/11/01 00:00\", \"2026/11/30 23:59\")", jira.LastJql);
        Assert.False(worked.GetProperty("truncated").GetBoolean());
        var issues = worked.GetProperty("issues")
            .EnumerateArray()
            .ToList();
        Assert.Equal(["OPS-2", "OPS-3"], issues.Select(issue => issue.GetProperty("key").GetString()));

        var (ended, ongoing) = (issues[0], issues[1]);
        Assert.Equal($"{Site}/browse/OPS-2", ended.GetProperty("url").GetString());
        Assert.Equal(
            ("done", "in_progress"),
            (ended.GetProperty("status_category").GetString(), ended.GetProperty("initial_category").GetString()));
        Assert.Equal(
            ("2026-10-20T09:00:00+02:00", "2026-11-12T16:00:00+01:00"),
            (ended.GetProperty("started_at").GetString(), ended.GetProperty("ended_at").GetString()));
        Assert.Equal(
            """[{"at":"2026-11-12T16:00:00+01:00","from":"In Progress","to":"Done","from_category":"in_progress","to_category":"done"}]""",
            JsonSerializer.Serialize(ended.GetProperty("changes")).Replace("\\u002B", "+"));
        // In progress without any change Jira kept: started when created
        Assert.Equal("2026-11-05T08:00:00+01:00", ongoing.GetProperty("started_at").GetString());
        Assert.Equal(JsonValueKind.Null, ongoing.GetProperty("ended_at").ValueKind);

        (await Get(
            "/api/jira/worked-issues",
            new Dictionary<string, object?>
            {
                ["from"] = "2026-11-30",
                ["to"] = "2026-11-01",
            })).AssertUnprocessableContent();

        jira.SearchStatus = 401;
        (await Get("/api/jira/worked-issues", November)).AssertStatus(StatusCode.BadGateway);
    }


    [Fact]
    public async Task TheWorkedIssuesAreClassifiedByTheColumnsOfTheBoard()
    {
        await LoginAs();
        await Save();
        await Sync();

        // Waited months in the first column, worked on in November: it starts then
        var waited = jira.Issue(
            "200",
            "OPS-2",
            Fields(("status", FakeJira.Status("22")), ("created", "2026-08-01T10:00:00.000+0200")));
        waited["changelog"] = new JsonObject
        {
            ["histories"] = new JsonArray(
                FakeJira.StatusChange("2026-08-01T10:00:00.000+0200", "1", "11"),
                FakeJira.StatusChange("2026-11-26T11:00:00.000+0100", "11", "22")),
        };
        // Moved inside the first column only: never worked on
        var untouched = jira.Issue("300", "OPS-3", Fields(("status", FakeJira.Status("11"))));
        untouched["changelog"] = new JsonObject
        {
            ["histories"] = new JsonArray(FakeJira.StatusChange("2026-11-10T10:00:00.000+0100", "1", "11")),
        };
        // "Fix" is in the last column: done for the board, whatever Jira's category
        var fixed_ = jira.Issue("400", "OPS-4", Fields(("status", FakeJira.Status("32"))));
        fixed_["changelog"] = new JsonObject
        {
            ["histories"] = new JsonArray(
                FakeJira.StatusChange("2026-11-03T10:00:00.000+0100", "11", "21"),
                FakeJira.StatusChange("2026-11-04T18:00:00.000+0100", "21", "32")),
        };
        jira.Worked = ["OPS-2", "OPS-3", "OPS-4"];

        var worked = (await Get("/api/jira/worked-issues", November)).AssertOk()
            .Json()
            .GetProperty("issues")
            .EnumerateArray()
            .ToList();
        Assert.Equal(["OPS-4", "OPS-2"], worked.Select(issue => issue.GetProperty("key").GetString()));
        Assert.Equal(
            ("done", "2026-11-04T18:00:00+01:00"),
            (worked[0].GetProperty("status_category").GetString(), worked[0].GetProperty("ended_at").GetString()));
        Assert.Equal(
            ("todo", "2026-11-26T11:00:00+01:00"),
            (worked[1].GetProperty("initial_category").GetString(), worked[1].GetProperty("started_at").GetString()));
        Assert.Equal(JsonValueKind.Null, worked[1].GetProperty("ended_at").ValueKind);
    }
}
