using System.Text.Json;
using App.Domain.Integrations;
using App.Domain.Integrations.Bitbucket;
using App.Models;
using Cube.Testing;
using Cube.Web.Http;
using Cube.Web.Routing;
using Tests.Support;

namespace Tests.Controllers;

public sealed class BitbucketTest : TowerTestCase
{
    const string Api = FakeBitbucket.Api;

    const string Diff =
        "diff --git a/src/Login.php b/src/Login.php\n--- a/src/Login.php\n+++ b/src/Login.php\n@@ -1 +1 @@\n-old\n+new\n"
        + "diff --git a/docs/a.md b/docs/a.md\n--- a/docs/a.md\n+++ b/docs/a.md\n@@ -1 +1 @@\n-a\n+b\n";

    readonly FakeBitbucket forge = new();


    public BitbucketTest() => MockHttp<BitbucketClient>(forge.Routes());


    async Task<JsonElement> Save(
        string workspace = "team",
        string email = "me@example.com",
        string? token = "the-api-token") =>
        (await PutJson(
            "/api/integrations/bitbucket",
            token is null
                ? new
                {
                    workspace,
                    email,
                }
                : new
                {
                    workspace,
                    email,
                    token,
                })).AssertOk()
        .Json();


    static Integration StoredIntegration() =>
        Integration.Select()
            .Where("type", IntegrationService.TypeBitbucket)
            .First()!;


    static PullRequest StoredPullRequest(string id) =>
        PullRequest.Select()
            .Where("external_id", id)
            .First()!;


    static PullRequestData Pr(string id = "1") => FakeBitbucket.PullRequest(id);


    static Dictionary<string, PullRequestReviewer> Reviewers(
        params (string Id, string Name, string Status)[] reviewers) =>
        reviewers.ToDictionary(
            reviewer => reviewer.Id,
            reviewer => new PullRequestReviewer(reviewer.Name, reviewer.Status));


    static Task Sync() => Inject<PullRequestSync>().Sync(StoredIntegration());


    // Newest first, without the login lines
    async Task<List<JsonElement>> History()
    {
        var lines = (await Get("/api/history")).AssertOk().Json();
        return
        [
            .. lines.EnumerateArray()
                .Where(line => line.GetProperty("type")
                    .GetString()!
                    .StartsWith("pr.", StringComparison.Ordinal))
        ];
    }


    async Task<List<string>> HistoryTypes() =>
        [.. (await History()).Select(line => line.GetProperty("type").GetString()!)];


    // The details of the newest line of each type
    async Task<Dictionary<string, JsonElement>> HistoryDetails()
    {
        var details = new Dictionary<string, JsonElement>();
        foreach (var line in Enumerable.Reverse(await History()))
            details[line.GetProperty("type").GetString()!] =
                JsonDocument.Parse(line.GetProperty("details").GetString()!).RootElement;

        return details;
    }


    void Mock(params Route[] routes) => MockHttp<BitbucketClient>(forge.Routes(routes));


    [Fact]
    public async Task TheRoutesRequireAuthentication()
    {
        (await Get("/api/integrations/bitbucket")).AssertUnauthorized();
        (await Get("/api/pull-requests")).AssertUnauthorized();
        (await Get("/api/repositories/api/pull-requests")).AssertUnauthorized();
    }


    [Fact]
    public async Task TheTokenIsEncryptedAndNeverGivenBack()
    {
        await LoginAs();
        var body = await Save();

        Assert.DoesNotContain("the-api-token", body.GetRawText());
        Assert.DoesNotContain("the-api-token", StoredIntegration().Credentials);
        Assert.Equal("team", body.GetProperty("workspace").GetString());

        var credentials = StoredIntegration().Credentials;
        await Save(email: "other@example.com", token: null);
        Assert.Equal(credentials, StoredIntegration().Credentials);
    }


    [Fact]
    public async Task ANewIntegrationNeedsAToken()
    {
        await LoginAs();

        (await PutJson(
            "/api/integrations/bitbucket",
            new
            {
                workspace = "team",
                email = "me@example.com",
            })).AssertUnprocessableContent();
        (await PutJson(
            "/api/integrations/bitbucket",
            new
            {
                workspace = "../evil",
                email = "me@example.com",
                token = "x",
            })).AssertUnprocessableContent();
    }


    [Fact]
    public async Task TheFirstSyncIsTheReferenceThenTheDifferencesAreLogged()
    {
        await LoginAs();
        await Save();
        forge.Open = [Pr("1")];

        await Sync();
        Assert.Equal(1, PullRequest.Select().Count());
        Assert.Empty(await HistoryTypes());
        Assert.Null(StoredIntegration().LastError);

        forge.Open = [Pr("1") with { CommentCount = 2 }, Pr("2")];
        await Sync();
        Assert.Equal(["pr.commented", "pr.opened"], (await HistoryTypes()).Order());

        forge.Open = [Pr("2")];
        forge.Final = new() { ["1"] = Pr("1") with { State = PullRequestData.StateMerged } };
        await Sync();
        Assert.Equal(PullRequestData.StateMerged, StoredPullRequest("1").State);
        Assert.Equal("pr.merged", (await HistoryTypes())[0]);

        forge.Open = [];
        forge.Final = new() { ["2"] = Pr("2") with { State = PullRequestData.StateDeclined } };
        await Sync();
        Assert.Equal("pr.declined", (await HistoryTypes())[0]);
        Assert.Equal("declined", (await HistoryDetails())["pr.declined"].GetProperty("state").GetString());
    }


    [Fact]
    public async Task EachChangeIsAPreciseEventSentToTheDevices()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        await Save();
        forge.Open =
        [
            Pr("1") with
            {
                Draft = true,
                Reviewers = Reviewers(("u1", "Bob", PullRequestData.ReviewPending)),
            }
        ];
        await Sync();

        forge.Pipeline = PullRequestData.PipelineFailed;
        forge.Open =
        [
            Pr("1") with
            {
                Title = "Renamed",
                SourceCommit = "def",
                TargetBranch = "develop",
                CommentCount = 3,
                Reviewers = Reviewers(
                    ("u1", "Bob", PullRequestData.ReviewApproved),
                    ("u2", "Carol", PullRequestData.ReviewChangesRequested)),
            }
        ];
        await Sync();

        string[] expected =
        [
            "pr.commented", "pr.pipeline.failed", "pr.pushed", "pr.ready", "pr.retargeted", "pr.review.approved",
            "pr.review.changes_requested"
        ];
        Assert.Equal(expected, (await HistoryTypes()).Order());

        var details = await HistoryDetails();
        Assert.Equal(
            """{"source":"bitbucket","id":"1","repository":"team/api","title":"Renamed","url":"https://bitbucket.org/team/api/pull-requests/1","count":3,"from":0,"to":3}""",
            details["pr.commented"].GetRawText());
        Assert.Equal(
            ("success", "failed"),
            (details["pr.pipeline.failed"].GetProperty("from").GetString(),
                details["pr.pipeline.failed"].GetProperty("to").GetString()));
        Assert.Equal(
            ("main", "develop"),
            (details["pr.retargeted"].GetProperty("from").GetString(),
                details["pr.retargeted"].GetProperty("to").GetString()));
        Assert.Equal("Bob", details["pr.review.approved"].GetProperty("reviewer").GetString());
        Assert.Equal("Carol", details["pr.review.changes_requested"].GetProperty("reviewer").GetString());
        Assert.Equal(expected, announced.Types.Where(type => type.StartsWith("pr.", StringComparison.Ordinal)).Order());

        forge.Pipeline = PullRequestData.PipelineSuccess;
        forge.Open =
        [
            forge.Open[0] with
            {
                Title = "Renamed again",
                SourceCommit = "ghi",
            }
        ];
        await Sync();
        Assert.Equal(["pr.pipeline.succeeded", "pr.pushed"], (await HistoryTypes()).Take(2).Order());
        Assert.Equal(9, (await HistoryTypes()).Count);
    }


    [Fact]
    public async Task ThePipelineIsOnlyAskedWhenItCanHaveChanged()
    {
        await LoginAs();
        await Save();
        forge.Open = [Pr("1")];

        await Sync();
        await Sync();
        Assert.Equal(1, forge.PipelineCalls);

        forge.Open = [Pr("1") with { SourceCommit = "def" }];
        forge.Pipeline = PullRequestData.PipelineRunning;
        await Sync();
        await Sync();
        Assert.Equal(3, forge.PipelineCalls);
    }


    [Fact]
    public async Task AFailureKeepsTheStoredStateAndReportsTheError()
    {
        await LoginAs();
        await Save();
        forge.Open = [Pr("1")];
        await Sync();

        forge.Failing = true;
        forge.Open = [];
        await Sync();

        Assert.Equal("Bitbucket answered 401 on /user", StoredIntegration().LastError);
        Assert.Equal(1, PullRequest.Select().Count());

        var synced = (await PostJson("/api/integrations/bitbucket/sync")).AssertOk().Json();
        Assert.Equal("Bitbucket answered 401 on /user", synced.GetProperty("last_error").GetString());
    }


    [Fact]
    public async Task TheReviewersStayInTheirWorkspace()
    {
        await LoginAs();
        await Save();
        forge.Open =
        [
            Pr("1") with
            {
                Reviewers = Reviewers(
                    ("u1", "Bob", PullRequestData.ReviewApproved),
                    ("u2", "Carol", PullRequestData.ReviewPending)),
            }
        ];
        await Sync();

        var approvals = (await Get("/api/pull-requests/approvals")).AssertOk().Json();
        Assert.Equal(
            ["approved", "pending"],
            approvals.EnumerateArray()
                .Select(approval => approval.GetProperty("status").GetString())
                .Order());
        Assert.Equal(
            1,
            (await Get("/api/pull-requests")).AssertOk()
            .Json()
            .GetArrayLength());

        (await Post("/api/auth/logout")).AssertNoContent();
        await LoginAs("bob@tower.test");

        Assert.Equal(
            0,
            (await Get("/api/pull-requests")).AssertOk()
            .Json()
            .GetArrayLength());
        Assert.Equal(
            0,
            (await Get("/api/pull-requests/approvals")).AssertOk()
            .Json()
            .GetArrayLength());
        (await Get("/api/integrations/bitbucket")).AssertNotFound();
    }


    [Fact]
    public async Task AnotherAccountStartsFromANewReference()
    {
        await LoginAs();
        await Save();
        forge.Open = [Pr("1")];
        await Sync();

        await Save(workspace: "other", token: null);
        Assert.Equal(
            0,
            (await Get("/api/pull-requests")).AssertOk()
            .Json()
            .GetArrayLength());

        forge.Open = [Pr("2")];
        await Sync();
        Assert.Empty(await HistoryTypes());
    }


    [Fact]
    public async Task DeletingTheIntegrationForgetsItsPullRequests()
    {
        await LoginAs();
        await Save();
        forge.Open = [Pr("1") with { Reviewers = Reviewers(("u1", "Bob", PullRequestData.ReviewApproved)) }];
        await Sync();

        (await Delete("/api/integrations/bitbucket")).AssertNoContent();

        Assert.Equal(0, PullRequest.Select().Count());
        Assert.Equal(0, PullRequestApprovals.Select().Count());
        (await Delete("/api/integrations/bitbucket")).AssertNotFound();
    }


    [Fact]
    public async Task TheClosedPullRequestsArePurgedAfterTheRetention()
    {
        await LoginAs();
        await Save();
        forge.Open = [Pr("1"), Pr("2")];
        await Sync();
        forge.Open = [Pr("2")];
        forge.Final = new() { ["1"] = Pr("1") with { State = PullRequestData.StateMerged } };
        await Sync();

        PullRequest.Update()
            .Set("synced_at", DateTime.UtcNow.AddDays(-40))
            .Execute();

        Inject<IntegrationService>().PurgeClosedPullRequests(new IntegrationConfiguration());

        Assert.Null(
            PullRequest.Select()
                .Where("external_id", "1")
                .First());
        Assert.NotNull(
            PullRequest.Select()
                .Where("external_id", "2")
                .First());
    }


    [Fact]
    public async Task TheAnswersOfBitbucketAreTranslated()
    {
        MockHttp<BitbucketClient>(
            Route.Get($"{Api}/user", () => Response.Json(new { uuid = "{me}" })),
            Route.Get(
                $"{Api}/workspaces/team/pullrequests/{{any:user}}",
                (Request request, string user) => user == "{me}"
                    ? Response.Json(
                        new
                        {
                            values = new[]
                            {
                                new
                                {
                                    id = 7,
                                    title = "Add login",
                                    state = "OPEN",
                                    draft = true,
                                    comment_count = 3,
                                    author = new { display_name = "Alice" },
                                    source = new
                                    {
                                        branch = new { name = "login" },
                                        commit = new { hash = "abc123" },
                                    },
                                    destination = new
                                    {
                                        branch = new { name = "main" },
                                        repository = new { full_name = "team/api" },
                                    },
                                    links = new
                                    {
                                        html = new { href = "https://bitbucket.org/team/api/pull-requests/7" },
                                    },
                                    participants = new object[]
                                    {
                                        new
                                        {
                                            role = "REVIEWER",
                                            approved = true,
                                            state = "approved",
                                            user = new
                                            {
                                                account_id = "u1",
                                                display_name = "Bob",
                                            },
                                        },
                                        new
                                        {
                                            role = "REVIEWER",
                                            approved = false,
                                            state = "changes_requested",
                                            user = new
                                            {
                                                account_id = "u2",
                                                display_name = "Carol",
                                            },
                                        },
                                        new
                                        {
                                            role = "REVIEWER",
                                            approved = false,
                                            state = (string?)null,
                                            user = new
                                            {
                                                account_id = "u3",
                                                display_name = "Dan",
                                            },
                                        },
                                        new
                                        {
                                            role = "PARTICIPANT",
                                            approved = false,
                                            state = (string?)null,
                                            user = new
                                            {
                                                account_id = "u4",
                                                display_name = "Eve",
                                            },
                                        },
                                    },
                                },
                            },
                        })
                    : Response.NotFound()),
            Route.Get(
                $"{Api}/repositories/team/api/pullrequests/7/statuses",
                () => Response.Json(
                    new { values = new[] { new { state = "SUCCESSFUL" }, new { state = "INPROGRESS" } } })),
            Route.Get(
                $"{Api}/repositories/team/api/pullrequests/8/statuses",
                () => Response.Json(new { values = new[] { new { state = "SUCCESSFUL" }, new { state = "FAILED" } } })),
            Route.Get(
                $"{Api}/repositories/team/api/pullrequests/9/statuses",
                () => Response.Json(new { values = Array.Empty<object>() })));
        var provider = new BitbucketProvider(new BitbucketClient("me@example.com", "token"), "team");

        var pullRequest = (await provider.OpenPullRequests()).Single();

        Assert.Equal(
            ("7", "team/api", PullRequestData.StateOpen, true),
            (pullRequest.ExternalId, pullRequest.Repository, pullRequest.State, pullRequest.Draft));
        Assert.Equal(
            ("login", "main", 3L),
            (pullRequest.SourceBranch, pullRequest.TargetBranch, pullRequest.CommentCount));
        Assert.Equal(
            Reviewers(("u1", "Bob", "approved"), ("u2", "Carol", "changes_requested"), ("u3", "Dan", "pending")),
            pullRequest.Reviewers);
        Assert.Equal(PullRequestData.PipelineRunning, await provider.PipelineStatus("team/api", "7"));
        Assert.Equal(PullRequestData.PipelineFailed, await provider.PipelineStatus("team/api", "8"));
        Assert.Equal(PullRequestData.PipelineNone, await provider.PipelineStatus("team/api", "9"));
    }


    static object BitbucketComment(
        int id,
        string created,
        string body,
        object? inline = null,
        object? parent = null,
        object? resolution = null,
        bool deleted = false,
        bool pending = false) =>
        new
        {
            id,
            created_on = created,
            content = new { raw = body },
            user = new { display_name = "Bob" },
            deleted,
            pending,
            inline,
            parent,
            resolution,
        };


    [Fact]
    public async Task APullRequestIsReadWithItsDescriptionAndComments()
    {
        await LoginAs();
        await Save();
        forge.Open = [Pr("7")];
        await Sync();
        var id = StoredPullRequest("7").Id;

        Mock(
            Route.Get(
                $"{Api}/repositories/team/api/pullrequests/7",
                () => Response.Json(
                    new
                    {
                        id = 7,
                        title = "Add login",
                        state = "OPEN",
                        summary = new { raw = "## Context\nThe login page" },
                        author = new { display_name = "Alice" },
                        source = new
                        {
                            branch = new { name = "login" },
                            commit = new { hash = "abc" },
                        },
                        destination = new
                        {
                            branch = new { name = "main" },
                            repository = new { full_name = "team/api" },
                        },
                        links = new { html = new { href = "https://bitbucket.org/team/api/pull-requests/7" } },
                    })),
            Route.Get(
                $"{Api}/repositories/team/api/pullrequests/7/diffstat",
                () => Response.Json(
                    new
                    {
                        values = new object[]
                        {
                            new
                            {
                                status = "modified",
                                lines_added = 12,
                                lines_removed = 3,
                                old = new { path = "src/Login.php" },
                                @new = new { path = "src/Login.php" },
                            },
                            new
                            {
                                status = "renamed",
                                lines_added = 0,
                                lines_removed = 0,
                                old = new { path = "old.md" },
                                @new = new { path = "docs/new.md" },
                            },
                            new
                            {
                                status = "removed",
                                lines_added = 0,
                                lines_removed = 8,
                                old = new { path = "legacy.php" },
                                @new = (object?)null,
                            },
                        },
                    })),
            Route.Get(
                $"{Api}/repositories/team/api/pullrequests/7/comments",
                (Request request) => request.Query.ContainsKey("page")
                    ? Response.Json(
                        new
                        {
                            values = new[]
                            {
                                BitbucketComment(2, "2026-11-10T11:00:00+00:00", "Done", parent: new { id = 1 }),
                                BitbucketComment(4, "2026-11-10T13:00:00+00:00", "", deleted: true),
                                BitbucketComment(5, "2026-11-10T14:00:00+00:00", "My draft", pending: true),
                            },
                        })
                    : Response.Json(
                        new
                        {
                            values = new[]
                            {
                                BitbucketComment(
                                    1,
                                    "2026-11-10T10:00:00+00:00",
                                    "Rename this",
                                    inline: new
                                    {
                                        path = "src/Login.php",
                                        from = (int?)null,
                                        to = 42,
                                    },
                                    resolution: new { type = "comment_resolution" }),
                                BitbucketComment(3, "2026-11-10T12:00:00+00:00", "Why ?"),
                            },
                            next = $"{BitbucketClient.BaseUrl}/repositories/team/api/pullrequests/7/comments?page=2",
                        })));

        var read = (await Get($"/api/pull-requests/{id}")).AssertOk().Json();
        Assert.Equal(id, read.GetProperty("id").GetInt64());
        Assert.Equal(
            ("7", "Add login", "## Context\nThe login page"),
            (read.GetProperty("number").GetString(), read.GetProperty("title").GetString(),
                read.GetProperty("description").GetString()));
        var comments = read.GetProperty("comments")
            .EnumerateArray()
            .ToList();
        Assert.Equal(
            ["Rename this", "Done", "Why ?"],
            comments.Select(comment => comment.GetProperty("body").GetString()));
        Assert.Equal([null, "1", null], comments.Select(comment => comment.GetProperty("parent").GetString()));
        Assert.Equal([true, true, false], comments.Select(comment => comment.GetProperty("resolved").GetBoolean()));
        Assert.Equal(
            ("src/Login.php", 42),
            (comments[0].GetProperty("path").GetString(), comments[0].GetProperty("line").GetInt32()));
        Assert.Equal(JsonValueKind.Null, comments[2].GetProperty("path").ValueKind);
        var files = read.GetProperty("files")
            .EnumerateArray()
            .ToList();
        Assert.Equal(
            ["src/Login.php", "docs/new.md", "legacy.php"],
            files.Select(file => file.GetProperty("path").GetString()));
        Assert.Equal([null, "old.md", null], files.Select(file => file.GetProperty("previous_path").GetString()));
        Assert.Equal(["modified", "renamed", "removed"], files.Select(file => file.GetProperty("status").GetString()));

        // The same pull request, by its repository and number
        Assert.Equal(
            read.GetRawText(),
            (await Get("/api/repositories/api/pull-requests/7")).AssertOk()
            .Json()
            .GetRawText());

        var unresolved = (await Get(
                $"/api/pull-requests/{id}",
                new Dictionary<string, object?> { ["unresolved"] = "1" })).AssertOk()
            .Json();
        Assert.Equal(
            ["Why ?"],
            unresolved.GetProperty("comments")
                .EnumerateArray()
                .Select(comment => comment.GetProperty("body").GetString()));

        (await Get("/api/pull-requests/999")).AssertNotFound();

        (await Post("/api/auth/logout")).AssertNoContent();
        await LoginAs("bob@tower.test");
        (await Get($"/api/pull-requests/{id}")).AssertNotFound();
    }


    static object OtherPullRequest(int id, string branch) =>
        new
        {
            id,
            title = $"Change of Bob {id}",
            state = "OPEN",
            author = new { display_name = "Bob" },
            comment_count = 2,
            summary = new { raw = "Please review" },
            source = new
            {
                branch = new { name = branch },
                commit = new { hash = "def" },
            },
            destination = new
            {
                branch = new { name = "main" },
                repository = new { full_name = "team/api" },
            },
            links = new { html = new { href = $"https://bitbucket.org/team/api/pull-requests/{id}" } },
            participants = new[]
            {
                new
                {
                    role = "REVIEWER",
                    approved = false,
                    state = (string?)null,
                    user = new
                    {
                        account_id = "me",
                        display_name = "Alice",
                    },
                },
            },
        };


    IReadOnlyDictionary<string, object?> searched = new Dictionary<string, object?>();


    void FakeRepository(Response? diffstat = null) =>
        Mock(
            Route.Get(
                $"{Api}/repositories/team/api/pullrequests",
                (Request request) =>
                {
                    searched = request.Query;
                    return Response.Json(
                        new { values = new[] { OtherPullRequest(30, "feature-bob"), OtherPullRequest(7, "login") } });
                }),
            Route.Get(
                $"{Api}/repositories/team/api/pullrequests/30",
                () => Response.Json(OtherPullRequest(30, "feature-bob"))),
            Route.Get(
                $"{Api}/repositories/team/api/pullrequests/30/comments",
                () => Response.Json(new { values = Array.Empty<object>() })),
            Route.Get(
                $"{Api}/repositories/team/api/pullrequests/30/diffstat",
                () => diffstat ?? Response.Json(new { values = Array.Empty<object>() })),
            Route.Get($"{Api}/repositories/team/api/pullrequests/30/diff", () => Response.Text(Diff)),
            Route.Get(
                $"{Api}/repositories/team/api/pullrequests/31/diff",
                () => Response.Text(new string('+', 300 * 1024))));


    [Fact]
    public async Task AnyPullRequestOfARepositoryIsFoundByItsBranch()
    {
        await LoginAs();
        await Save();
        forge.Open = [Pr("7")];
        await Sync();
        FakeRepository();

        var found = (await Get(
                "/api/repositories/api/pull-requests",
                new Dictionary<string, object?> { ["branch"] = "feature-\"bob\"" })).AssertOk()
            .Json();
        Assert.Equal("source.branch.name = \"feature-\\\"bob\\\"\"", searched["q"]);
        Assert.Equal(("OPEN", "20", "-updated_on"), (searched["state"], searched["pagelen"], searched["sort"]));
        Assert.Equal(
            ["30", "7"],
            found.EnumerateArray().Select(pullRequest => pullRequest.GetProperty("number").GetString()));

        // Only the followed one has a Tower id
        Assert.Equal(JsonValueKind.Null, found[0].GetProperty("id").ValueKind);
        Assert.Equal(StoredPullRequest("7").Id, found[1].GetProperty("id").GetInt64());
        Assert.Equal("""[{"name":"Alice","status":"pending"}]""", found[0].GetProperty("reviewers").GetRawText());

        (await Get(
            "/api/repositories/api/pull-requests",
            new Dictionary<string, object?>
            {
                ["state"] = "merged",
                ["limit"] = "5",
            })).AssertOk();
        Assert.Equal(("MERGED", "5"), (searched["state"], searched["pagelen"]));
        Assert.False(searched.ContainsKey("q"));
        (await Get("/api/repositories/api/pull-requests", new Dictionary<string, object?> { ["state"] = "closed" }))
            .AssertUnprocessableContent();
        (await Get("/api/repositories/api/pull-requests", new Dictionary<string, object?> { ["limit"] = "500" }))
            .AssertUnprocessableContent();
        (await Get("/api/repositories/other/pull-requests")).AssertNotFound();

        // No route takes it: Bitbucket is never asked
        searched = new Dictionary<string, object?>();
        await Get("/api/repositories/.hidden/pull-requests");
        Assert.Empty(searched);

        var read = (await Get("/api/repositories/api/pull-requests/30")).AssertOk().Json();
        Assert.Equal(JsonValueKind.Null, read.GetProperty("id").ValueKind);
        Assert.Equal(
            ("Bob", "Please review"),
            (read.GetProperty("author").GetString(), read.GetProperty("description").GetString()));
    }


    [Fact]
    public async Task APullRequestIsReadWithoutItsFilesWhenTheTokenCannotReadTheRepository()
    {
        await LoginAs();
        await Save();
        FakeRepository(
            Response.Json(
                new
                {
                    type = "error",
                    error = new { message = "Your credentials lack one or more required privilege scopes." },
                },
                403));

        var read = (await Get("/api/repositories/api/pull-requests/30")).AssertOk().Json();

        Assert.Equal("Please review", read.GetProperty("description").GetString());
        Assert.Equal(0, read.GetProperty("comments").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, read.GetProperty("files").ValueKind);
    }


    [Fact]
    public async Task TheDiffIsTextNarrowedByPath()
    {
        await LoginAs();
        await Save();
        FakeRepository();

        var whole = (await Get("/api/repositories/api/pull-requests/30/diff")).AssertOk()
            .AssertHeader("Content-Type", "text/plain; charset=utf-8");
        Assert.Equal(Diff, whole.Body);

        var docs = (await Get(
                "/api/repositories/api/pull-requests/30/diff",
                new Dictionary<string, object?> { ["path"] = "docs/" })).AssertOk()
            .Body;
        Assert.StartsWith("diff --git a/docs/a.md", docs);
        Assert.DoesNotContain("Login", docs);
        Assert.Contains(
            "Login",
            (await Get(
                "/api/repositories/api/pull-requests/30/diff",
                new Dictionary<string, object?> { ["path"] = "src/Login.php" })).Body);
        (await Get(
            "/api/repositories/api/pull-requests/30/diff",
            new Dictionary<string, object?> { ["path"] = "src/Log" })).AssertNotFound();

        (await Get("/api/repositories/api/pull-requests/31/diff")).AssertStatus(StatusCode.ContentTooLarge);
        (await Get("/api/repositories/api/pull-requests/32/diff")).AssertNotFound();
    }


    [Fact]
    public async Task WithoutIntegrationNoRepositoryIsRead()
    {
        await LoginAs();
        FakeRepository();

        (await Get("/api/repositories/api/pull-requests")).AssertNotFound();
        (await Get("/api/repositories/api/pull-requests/30")).AssertNotFound();
        (await Get("/api/repositories/api/pull-requests/30/diff")).AssertNotFound();
        (await PostJson(
            "/api/repositories/api/pull-requests",
            new
            {
                title = "Add login",
                source_branch = "login",
            })).AssertNotFound();
        (await PutJson("/api/repositories/api/pull-requests/30/ready")).AssertNotFound();
        (await PostJson("/api/repositories/api/pull-requests/30/comments", new { body = "Hello" })).AssertNotFound();
        (await PutJson("/api/repositories/api/pull-requests/30/comments/1/resolution", new { resolved = true }))
            .AssertNotFound();
    }


    readonly List<JsonElement> posted = [];


    void FakeCommentedRepository(Response? refusal = null) =>
        Mock(
            Route.Post(
                $"{Api}/repositories/team/api/pullrequests/7/comments",
                (Request request) =>
                {
                    var comment = JsonDocument.Parse(request.Body).RootElement.Clone();
                    posted.Add(comment);
                    if (refusal is not null)
                        return refusal;

                    var answer = new Dictionary<string, object?>
                    {
                        ["id"] = 40 + posted.Count,
                        ["created_on"] = "2026-12-02T10:00:00+00:00",
                        ["content"] = new
                        {
                            raw = comment.GetProperty("content")
                                .GetProperty("raw")
                                .GetString(),
                        },
                        ["user"] = new { display_name = "Alice" },
                    };
                    foreach (var key in new[] { "parent", "inline" })
                        if (comment.TryGetProperty(key, out var value))
                            answer[key] = value;

                    return Response.Json(answer, StatusCode.Created);
                }),
            Route.Get(
                $"{Api}/repositories/team/api/pullrequests/7",
                () => Response.Json(
                    FakeBitbucket.Json(
                        Pr("7") with
                        {
                            SourceBranch = "login",
                            CommentCount = posted.Count,
                        }))));


    [Fact]
    public async Task APullRequestIsCommentedAndAnswered()
    {
        await LoginAs();
        await Save();
        forge.Open = [Pr("7") with { SourceBranch = "login" }];
        await Sync();
        FakeCommentedRepository();

        (await PostJson("/api/repositories/api/pull-requests/7/comments", new { body = "  Looks good  " }))
            .AssertCreated()
            .AssertJson(
                new
                {
                    id = "41",
                    parent = (string?)null,
                    author = "Alice",
                    created = "2026-12-02T10:00:00+00:00",
                    body = "Looks good",
                    path = (string?)null,
                    line = (long?)null,
                    resolved = false,
                });
        Assert.Equal("""{"content":{"raw":"Looks good"}}""", posted[0].GetRawText());

        var inline = (await PostJson(
                "/api/repositories/api/pull-requests/7/comments",
                new
                {
                    body = "Rename this",
                    path = "src/Login.php",
                    line = 42,
                })).AssertCreated()
            .Json();
        Assert.Equal("""{"path":"src/Login.php","to":42}""", posted[1].GetProperty("inline").GetRawText());
        Assert.Equal(
            ("src/Login.php", 42),
            (inline.GetProperty("path").GetString(), inline.GetProperty("line").GetInt32()));

        (await PostJson(
            "/api/repositories/api/pull-requests/7/comments",
            new
            {
                body = "On the whole file",
                path = "src/Login.php",
            })).AssertCreated();
        Assert.Equal("""{"path":"src/Login.php"}""", posted[2].GetProperty("inline").GetRawText());

        var reply = (await PostJson(
                "/api/repositories/api/pull-requests/7/comments",
                new
                {
                    body = "Done",
                    parent = 41,
                })).AssertCreated()
            .Json();
        Assert.Equal("""{"id":41}""", posted[3].GetProperty("parent").GetRawText());
        Assert.False(posted[3].TryGetProperty("inline", out _));
        Assert.Equal("41", reply.GetProperty("parent").GetString());

        // Each comment of a followed pull request is logged as the user's, then the sync sees nothing new
        Assert.Equal(4, StoredPullRequest("7").CommentCount);
        var commented = (await History()).Where(line => line.GetProperty("type").GetString() == "pr.commented")
            .ToList();
        Assert.Equal(4, commented.Count);
        Assert.All(commented, line => Assert.Equal("user", line.GetProperty("origin").GetString()));
        forge.Open =
        [
            Pr("7") with
            {
                SourceBranch = "login",
                CommentCount = 4,
            }
        ];
        await Sync();
        Assert.Equal(4, (await HistoryTypes()).Count(type => type == "pr.commented"));

        object[] invalid =
        [
            new { body = "   " },
            new
            {
                body = "Here",
                line = 3,
            },
            new
            {
                body = "Here",
                parent = "41",
                path = "src/Login.php",
            },
            new
            {
                body = "Here",
                parent = "abc",
            },
            new
            {
                body = "Here",
                path = "a.php",
                line = 0,
            },
        ];
        foreach (var body in invalid)
            (await PostJson("/api/repositories/api/pull-requests/7/comments", body)).AssertUnprocessableContent();
        Assert.Equal(4, posted.Count);
    }


    [Fact]
    public async Task ARefusedCommentGivesTheReasonOfBitbucket()
    {
        await LoginAs();
        await Save();
        FakeCommentedRepository(
            Response.Json(
                new
                {
                    type = "error",
                    error = new { message = "Your credentials lack one or more required privilege scopes." },
                },
                403));

        var refused = (await PostJson("/api/repositories/api/pull-requests/7/comments", new { body = "Hello" }))
            .AssertUnprocessableContent()
            .Json();
        Assert.Equal(
            "Your credentials lack one or more required privilege scopes.",
            refused.GetProperty("error").GetString());

        FakeCommentedRepository(
            Response.Json(
                new
                {
                    type = "error",
                    error = new { message = "No such comment" },
                },
                404));
        (await PostJson(
            "/api/repositories/api/pull-requests/7/comments",
            new
            {
                body = "Hello",
                parent = "999",
            })).AssertNotFound();

        // Not followed: nothing to log
        Assert.Empty(await HistoryTypes());
    }


    [Fact]
    public async Task AThreadIsResolvedThenReopened()
    {
        await LoginAs();
        await Save();
        var calls = new List<string>();
        Mock(
            Route.Post(
                $"{Api}/repositories/team/api/pullrequests/7/comments/41/resolve",
                () =>
                {
                    calls.Add("resolve");
                    return Response.Json(
                        new
                        {
                            type = "comment_resolution",
                            created_on = "2026-12-02T10:00:00+00:00",
                        });
                }),
            Route.Delete(
                $"{Api}/repositories/team/api/pullrequests/7/comments/41/resolve",
                () =>
                {
                    calls.Add("reopen");
                    return Response.NoContent();
                }),
            Route.Post(
                $"{Api}/repositories/team/api/pullrequests/7/comments/42/resolve",
                () =>
                    Response.Json(
                        new
                        {
                            type = "error",
                            error = new { message = "Comment is already resolved." },
                        },
                        StatusCode.Conflict)));

        (await PutJson("/api/repositories/api/pull-requests/7/comments/41/resolution", new { resolved = true }))
            .AssertOk()
            .AssertJson(
                new
                {
                    comment = "41",
                    resolved = true,
                });
        (await PutJson("/api/repositories/api/pull-requests/7/comments/41/resolution", new { resolved = false }))
            .AssertOk()
            .AssertJson(
                new
                {
                    comment = "41",
                    resolved = false,
                });
        Assert.Equal(["resolve", "reopen"], calls);

        (await PutJson("/api/repositories/api/pull-requests/7/comments/42/resolution", new { resolved = true }))
            .AssertUnprocessableContent()
            .AssertJson(new { error = "Comment is already resolved." });
        (await PutJson("/api/repositories/api/pull-requests/7/comments/41/resolution", new { }))
            .AssertUnprocessableContent();
    }


    readonly List<JsonElement> opened = [];
    readonly List<JsonElement> updated = [];


    void FakeOpeningRepository(Response? refusal = null)
    {
        Dictionary<string, object?> Created(bool draft)
        {
            var created = FakeBitbucket.Json(
                Pr("50") with
                {
                    Title = "Change of Bob 50",
                    SourceBranch = "feature-x",
                    Draft = draft,
                });
            created["summary"] = new { raw = "## Why" };
            return created;
        }

        Mock(
            Route.Post(
                $"{Api}/repositories/team/api/pullrequests",
                (Request request) =>
                {
                    var body = JsonDocument.Parse(request.Body).RootElement.Clone();
                    opened.Add(body);
                    return refusal ?? Response.Json(
                        Created(body.GetProperty("draft").GetBoolean()),
                        StatusCode.Created);
                }),
            Route.Get(
                $"{Api}/repositories/team/api/pullrequests/50/diffstat",
                () => Response.Json(new { values = Array.Empty<object>() })),
            Route.Get($"{Api}/repositories/team/api/pullrequests/50", () => Response.Json(Created(true))),
            Route.Put(
                $"{Api}/repositories/team/api/pullrequests/50",
                (Request request) =>
                {
                    var body = JsonDocument.Parse(request.Body).RootElement.Clone();
                    updated.Add(body);
                    return Response.Json(Created(body.GetProperty("draft").GetBoolean()));
                }));
    }


    [Fact]
    public async Task APullRequestIsOpenedAsADraft()
    {
        await LoginAs();
        await Save();
        await Sync();
        FakeOpeningRepository();

        var created = (await PostJson(
                "/api/repositories/api/pull-requests",
                new
                {
                    title = "Add login",
                    source_branch = "feature-x",
                    description = "## Why",
                })).AssertCreated()
            .Json();
        Assert.Equal(
            """{"title":"Add login","description":"## Why","source":{"branch":{"name":"feature-x"}},"draft":true}""",
            opened[0].GetRawText());
        Assert.Equal(
            ("50", true, 0, 0),
            (created.GetProperty("number").GetString(), created.GetProperty("draft").GetBoolean(),
                created.GetProperty("comments").GetArrayLength(), created.GetProperty("files").GetArrayLength()));

        // Followed right away, its opening logged as the user's
        var row = StoredPullRequest("50");
        Assert.Equal(row.Id, created.GetProperty("id").GetInt64());
        Assert.Equal((true, PullRequestData.PipelinePending), (row.Draft, row.PipelineStatus));
        var history = await History();
        Assert.Equal(
            [("pr.opened", "user")],
            history.Select(line => (line.GetProperty("type").GetString(), line.GetProperty("origin").GetString())));

        forge.Open = [Pr("50") with { Draft = true }];
        await Sync();
        Assert.Equal(1, (await HistoryTypes()).Count(type => type == "pr.opened"));

        (await PostJson(
            "/api/repositories/api/pull-requests",
            new
            {
                title = "Add login",
                source_branch = "feature-x",
                target_branch = "develop",
                draft = false,
            })).AssertCreated();
        Assert.Equal("""{"branch":{"name":"develop"}}""", opened[1].GetProperty("destination").GetRawText());
        Assert.Equal(
            (false, ""),
            (opened[1].GetProperty("draft").GetBoolean(), opened[1].GetProperty("description").GetString()));

        (await PostJson("/api/repositories/api/pull-requests", new { source_branch = "feature-x" }))
            .AssertUnprocessableContent();
        (await PostJson("/api/repositories/api/pull-requests", new { title = "Add login" }))
            .AssertUnprocessableContent();
        (await PostJson(
            "/api/repositories/api/pull-requests",
            new
            {
                title = "  ",
                source_branch = "feature-x",
            })).AssertUnprocessableContent();
        Assert.Equal(2, opened.Count);
    }


    [Fact]
    public async Task ADraftIsMarkedReady()
    {
        await LoginAs();
        await Save();
        await Sync();
        FakeOpeningRepository();
        (await PostJson(
            "/api/repositories/api/pull-requests",
            new
            {
                title = "Add login",
                source_branch = "feature-x",
            })).AssertCreated();

        var ready = (await PutJson("/api/repositories/api/pull-requests/50/ready")).AssertOk().Json();

        Assert.Equal("""{"title":"Change of Bob 50","draft":false}""", updated.Single().GetRawText());
        Assert.Equal(("50", false), (ready.GetProperty("number").GetString(), ready.GetProperty("draft").GetBoolean()));
        Assert.False(StoredPullRequest("50").Draft);
        var newest = (await History())[0];
        Assert.Equal(
            ("pr.ready", "user"),
            (newest.GetProperty("type").GetString(), newest.GetProperty("origin").GetString()));

        (await PutJson("/api/repositories/api/pull-requests/51/ready")).AssertNotFound();
    }


    [Fact]
    public async Task ARefusedOpeningGivesTheReasonOfBitbucket()
    {
        await LoginAs();
        await Save();
        FakeOpeningRepository(
            Response.Json(
                new
                {
                    type = "error",
                    error = new { message = "There are no changes to be pulled" },
                },
                StatusCode.BadRequest));

        var refused = (await PostJson(
                "/api/repositories/api/pull-requests",
                new
                {
                    title = "Add login",
                    source_branch = "feature-x",
                })).AssertUnprocessableContent()
            .Json();

        Assert.Equal("There are no changes to be pulled", refused.GetProperty("error").GetString());
        Assert.Null(
            PullRequest.Select()
                .Where("external_id", "50")
                .First());
    }


    [Fact]
    public async Task OnlyItsOwnPullRequestsGetANewDescription()
    {
        await LoginAs();
        await Save();
        var description = "## Why";
        var changes = new List<JsonElement>();

        Dictionary<string, object?> Current(string id, string author)
        {
            var current = FakeBitbucket.Json(Pr(id) with { Title = $"Change {id}" });
            current["author"] = new
            {
                uuid = author,
                display_name = author == FakeBitbucket.AccountUuid ? "Me" : "Bob",
            };
            current["summary"] = new { raw = description };
            return current;
        }

        Mock(
            Route.Get(
                $"{Api}/repositories/team/api/pullrequests/50/comments",
                () => Response.Json(new { values = Array.Empty<object>() })),
            Route.Get(
                $"{Api}/repositories/team/api/pullrequests/50/diffstat",
                () => Response.Json(new { values = Array.Empty<object>() })),
            Route.Get(
                $"{Api}/repositories/team/api/pullrequests/50",
                () => Response.Json(Current("50", FakeBitbucket.AccountUuid))),
            Route.Get($"{Api}/repositories/team/api/pullrequests/51", () => Response.Json(Current("51", "bob-uuid"))),
            Route.Put(
                Api + "/repositories/team/api/pullrequests/{int:id}",
                (Request request, long id) =>
                {
                    var body = JsonDocument.Parse(request.Body).RootElement.Clone();
                    changes.Add(body);
                    description = body.GetProperty("description").GetString()!;
                    return Response.Json(Current(id.ToString(), FakeBitbucket.AccountUuid));
                }));

        var updated = (await PutJson(
                "/api/repositories/api/pull-requests/50/description",
                new { description = "## Context" })).AssertOk()
            .Json();

        Assert.Equal("""{"title":"Change 50","description":"## Context"}""", changes.Single().GetRawText());
        Assert.Equal(
            ("50", "## Context"),
            (updated.GetProperty("number").GetString(), updated.GetProperty("description").GetString()));

        var refused = (await PutJson(
                "/api/repositories/api/pull-requests/51/description",
                new { description = "## Mine" })).AssertUnprocessableContent()
            .Json();
        Assert.StartsWith("This pull request was opened by Bob", refused.GetProperty("error").GetString());
        (await PutJson("/api/repositories/api/pull-requests/52/description", new { description = "## Mine" }))
            .AssertNotFound();
        (await PutJson("/api/repositories/api/pull-requests/50/description", new { })).AssertUnprocessableContent();
        Assert.Single(changes);
    }
}
