using System.Text.Json;
using App.Domain.Integrations;
using App.Domain.Integrations.Bitbucket;
using App.Domain.Integrations.GitHub;
using App.Models;
using Cube.Testing;
using Cube.Web.Http;
using Cube.Web.Routing;
using Tests.Support;

namespace Tests.Controllers;

public sealed class GitHubTest : TowerTestCase
{
    readonly FakeGitHub forge = new();


    public GitHubTest() => MockHttp<GitHubClient>(forge.Routes());


    async Task<JsonElement> Save(string owner = "acme", string? token = FakeGitHub.Token) =>
        (await PutJson(
            "/api/integrations/github",
            token is null
                ? new { owner }
                : new
                {
                    owner,
                    token,
                })).AssertOk()
        .Json();


    static Integration StoredIntegration() =>
        Integration.Select()
            .Where("type", IntegrationService.TypeGitHub)
            .First()!;


    static PullRequest StoredPullRequest(string id) =>
        PullRequest.Select()
            .Where("external_id", id)
            .First()!;


    static PullRequestData Pr(string id = "1") => FakeGitHub.PullRequest(id);


    static Task Sync() => Inject<PullRequestSync>().Sync(StoredIntegration());


    void Mock(Func<string, JsonElement, object?>? graph = null, params Route[] routes) =>
        MockHttp<GitHubClient>(forge.Routes(graph, routes));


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


    static JsonElement Details(JsonElement line) =>
        JsonDocument.Parse(line.GetProperty("details").GetString()!).RootElement;


    [Fact]
    public async Task TheRoutesRequireAuthentication()
    {
        (await Get("/api/integrations/github")).AssertUnauthorized();
        (await PutJson(
            "/api/integrations/github",
            new
            {
                owner = "acme",
                token = FakeGitHub.Token,
            })).AssertUnauthorized();
    }


    [Fact]
    public async Task TheTokenIsCheckedEncryptedAndNeverGivenBack()
    {
        await LoginAs();
        var body = await Save();

        Assert.DoesNotContain(FakeGitHub.Token, body.GetRawText());
        Assert.DoesNotContain(FakeGitHub.Token, StoredIntegration().Credentials);
        Assert.Equal(
            ("acme", FakeGitHub.Account),
            (body.GetProperty("owner").GetString(), body.GetProperty("account").GetString()));

        var credentials = StoredIntegration().Credentials;
        Assert.Equal("other", (await Save(owner: "other", token: null)).GetProperty("owner").GetString());
        Assert.Equal(credentials, StoredIntegration().Credentials);
        (await Get("/api/integrations/github")).AssertOk()
            .AssertJson(
                new
                {
                    owner = "other",
                    account = FakeGitHub.Account,
                    last_synced_at = (DateTime?)null,
                    last_error = (string?)null,
                });

        (await PutJson(
                "/api/integrations/github",
                new
                {
                    owner = "acme",
                    token = "revoked",
                })).AssertUnprocessableContent()
            .AssertJson(new { error = "GitHub refused the token" });
        Assert.Equal(credentials, StoredIntegration().Credentials);
    }


    [Fact]
    public async Task ANewIntegrationNeedsAToken()
    {
        await LoginAs();

        (await PutJson("/api/integrations/github", new { owner = "acme" })).AssertUnprocessableContent();
        (await PutJson(
            "/api/integrations/github",
            new
            {
                owner = "../evil",
                token = FakeGitHub.Token,
            })).AssertUnprocessableContent();
        (await PutJson(
            "/api/integrations/github",
            new
            {
                owner = "-acme",
                token = FakeGitHub.Token,
            })).AssertUnprocessableContent();
        (await Get("/api/integrations/github")).AssertNotFound();
    }


    [Fact]
    public async Task TheFirstSyncIsTheReferenceThenTheDifferencesAreLoggedAsGitHub()
    {
        var announced = await AnnouncedEvents.Listen();
        await LoginAs();
        await Save();
        forge.Open =
        [
            Pr("1"), Pr("2") with
            {
                Repository = "elsewhere/tool",
                Url = "https://github.com/elsewhere/tool/pull/2",
            }
        ];

        await Sync();
        Assert.Equal(2, PullRequest.Select().Count());
        Assert.Empty(await HistoryTypes());
        Assert.Null(StoredIntegration().LastError);
        Assert.Equal("OpenPullRequests", forge.Queries[0].Operation);
        Assert.Equal(
            "is:pr is:open author:@me archived:false",
            forge.Queries[0].Variables.GetProperty("search").GetString());

        forge.Pipeline = "FAILURE";
        forge.Open =
        [
            Pr("1") with
            {
                SourceCommit = "def",
                Draft = false,
                CommentCount = 2,
            },
            Pr("2") with { Repository = "elsewhere/tool" }, Pr("3")
        ];
        await Sync();
        Assert.Equal(["pr.commented", "pr.opened", "pr.pipeline.failed", "pr.pushed"], (await HistoryTypes()).Order());
        Assert.All(
            await History(),
            line => Assert.Equal(
                "github",
                Details(line)
                    .GetProperty("source")
                    .GetString()));

        forge.Open = [Pr("3")];
        forge.Final = new()
        {
            ["1"] = Pr("1") with { State = PullRequestData.StateMerged },
            ["2"] = Pr("2") with
            {
                Repository = "elsewhere/tool",
                State = PullRequestData.StateDeclined,
            },
        };
        await Sync();
        Assert.Equal(PullRequestData.StateMerged, StoredPullRequest("1").State);
        Assert.Equal(PullRequestData.StateDeclined, StoredPullRequest("2").State);
        Assert.Equal(["pr.declined", "pr.merged"], (await HistoryTypes()).Take(2).Order());
        Assert.Contains("pr.merged", announced.Types);
    }


    [Fact]
    public async Task AFailureKeepsTheStoredStateAndReportsTheError()
    {
        await LoginAs();
        await Save();
        forge.Open = [Pr("1")];
        await Sync();

        Mock(null, Route.Post("/graphql", () => Response.Json(new { message = "Bad credentials" }, 401)));
        await Sync();

        Assert.Equal("GitHub answered 401 on /graphql: Bad credentials", StoredIntegration().LastError);
        Assert.Equal(1, PullRequest.Select().Count());
        var synced = (await PostJson("/api/integrations/github/sync")).AssertOk().Json();
        Assert.Equal("GitHub answered 401 on /graphql: Bad credentials", synced.GetProperty("last_error").GetString());
    }


    [Fact]
    public async Task AnotherAccountStartsFromANewReferenceButAnotherOwnerDoesNot()
    {
        await LoginAs();
        await Save();
        forge.Open = [Pr("1")];
        await Sync();

        await Save(owner: "other", token: null);
        Assert.Equal(
            1,
            (await Get("/api/pull-requests")).AssertOk()
            .Json()
            .GetArrayLength());

        var integration = StoredIntegration();
        integration.Settings = new Dictionary<string, object?>
        {
            ["owner"] = "other",
            ["account"] = "previous",
        };
        integration.Save();
        await Save();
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
        forge.Open =
        [
            Pr("1") with
            {
                Reviewers = new Dictionary<string, PullRequestReviewer>
                {
                    ["bob"] = new("bob", PullRequestData.ReviewApproved),
                },
            }
        ];
        await Sync();

        (await Delete("/api/integrations/github")).AssertNoContent();

        Assert.Equal(0, PullRequest.Select().Count());
        Assert.Equal(0, PullRequestApprovals.Select().Count());
        (await Delete("/api/integrations/github")).AssertNotFound();
    }


    [Fact]
    public async Task TheAnswersOfGitHubAreTranslated()
    {
        var node = FakeGitHub.Node(
            Pr("7") with
            {
                Draft = true,
                CommentCount = 2,
            });
        node["reviews"] = new
        {
            nodes = new object[]
            {
                new
                {
                    body = "Almost",
                    state = "CHANGES_REQUESTED",
                },
                new
                {
                    body = "",
                    state = "COMMENTED",
                },
            },
        };
        node["reviewThreads"] = new { nodes = new[] { new { comments = new { totalCount = 3 } } } };
        node["latestOpinionatedReviews"] = new
        {
            nodes = new object[]
            {
                new
                {
                    state = "APPROVED",
                    author = new { login = "bob" },
                },
                new
                {
                    state = "CHANGES_REQUESTED",
                    author = new { login = "carol" },
                },
                new
                {
                    state = "APPROVED",
                    author = new { login = "dan" },
                },
                new
                {
                    state = "DISMISSED",
                    author = new { login = "eve" },
                },
            },
        };
        node["reviewRequests"] = new
        {
            nodes = new object[]
            {
                new { requestedReviewer = new { login = "dan" } },
                new { requestedReviewer = new { slug = "backend" } },
            },
        };
        string? rollup = null;
        Mock((operation, _) => operation switch
        {
            "OpenPullRequests" => new
            {
                search = new
                {
                    pageInfo = new { hasNextPage = false },
                    nodes = new[] { node },
                },
            },
            "PullRequest" => new
            {
                repository = new
                {
                    pullRequest = new
                    {
                        commits = new
                        {
                            nodes = new[]
                            {
                                new
                                {
                                    commit = new
                                    {
                                        statusCheckRollup = rollup is null
                                            ? null
                                            : new { state = rollup },
                                    },
                                },
                            },
                        },
                    },
                },
            },
            _ => null,
        });
        var provider = new GitHubProvider(new GitHubClient(FakeGitHub.Token));

        var pullRequest = (await provider.OpenPullRequests()).Single();

        Assert.Equal(
            ("7", "acme/api", PullRequestData.StateOpen, true),
            (pullRequest.ExternalId, pullRequest.Repository, pullRequest.State, pullRequest.Draft));
        Assert.Equal(
            ("feature-7", "main", "abc", FakeGitHub.Account),
            (pullRequest.SourceBranch, pullRequest.TargetBranch, pullRequest.SourceCommit, pullRequest.Author));
        Assert.Equal(6L, pullRequest.CommentCount);
        Assert.Equal(
            new Dictionary<string, PullRequestReviewer>
            {
                ["bob"] = new("bob", PullRequestData.ReviewApproved),
                ["carol"] = new("carol", PullRequestData.ReviewChangesRequested),
                ["dan"] = new("dan", PullRequestData.ReviewPending),
                ["team:backend"] = new("backend", PullRequestData.ReviewPending),
            },
            pullRequest.Reviewers);

        Assert.Equal(PullRequestData.PipelineNone, await provider.PipelineStatus("acme/api", "7"));
        foreach (var (state, expected) in new[]
                 {
                     ("SUCCESS", "success"), ("FAILURE", "failed"), ("ERROR", "failed"), ("PENDING", "running"),
                     ("EXPECTED", "running"),
                 })
        {
            rollup = state;
            Assert.Equal(expected, await provider.PipelineStatus("acme/api", "7"));
        }
    }


    static object Thread(string id, long root, bool resolved) =>
        new
        {
            id,
            isResolved = resolved,
            comments = new { nodes = new[] { new { databaseId = root } } },
        };


    static object? Threads(string operation, params object[] threads) =>
        operation == "Threads"
            ? new
            {
                repository = new
                {
                    pullRequest = new
                    {
                        reviewThreads = new
                        {
                            pageInfo = new { hasNextPage = false },
                            nodes = threads,
                        },
                    },
                },
            }
            : null;


    void FakeRepository(Response? files = null) =>
        Mock(
            (operation, variables) => operation switch
            {
                "PullRequest" => new
                {
                    repository = new { pullRequest = Content(variables.GetProperty("number").GetInt64()) },
                },
                _ => Threads(operation, Thread("T1", 101, true), Thread("T2", 103, false)),
            },
            Route.Get(
                "/repos/acme/api/issues/30/comments",
                () => Response.Json(
                    new[]
                    {
                        new
                        {
                            id = 201,
                            user = new { login = "bob" },
                            created_at = "2026-11-10T09:00:00Z",
                            body = "Thanks",
                        },
                    })),
            Route.Get(
                "/repos/acme/api/pulls/30/reviews",
                () => Response.Json(
                    new[]
                    {
                        new
                        {
                            id = 301,
                            user = new { login = "carol" },
                            submitted_at = "2026-11-10T13:00:00Z",
                            body = "Please fix",
                            state = "CHANGES_REQUESTED",
                        },
                        new
                        {
                            id = 302,
                            user = new { login = "carol" },
                            submitted_at = "2026-11-10T13:00:01Z",
                            body = "",
                            state = "COMMENTED",
                        },
                    })),
            Route.Get(
                "/repos/acme/api/pulls/30/comments",
                () => Response.Json(
                    new object[]
                    {
                        new
                        {
                            id = 101,
                            user = new { login = "carol" },
                            created_at = "2026-11-10T10:00:00Z",
                            body = "Rename this",
                            path = "src/Login.php",
                            line = (int?)42,
                            original_line = 40,
                            in_reply_to_id = (int?)null,
                        },
                        new
                        {
                            id = 102,
                            user = new { login = FakeGitHub.Account },
                            created_at = "2026-11-10T11:00:00Z",
                            body = "Done",
                            path = "src/Login.php",
                            line = (int?)null,
                            original_line = 40,
                            in_reply_to_id = (int?)101,
                        },
                        new
                        {
                            id = 103,
                            user = new { login = "carol" },
                            created_at = "2026-11-10T12:00:00Z",
                            body = "Why ?",
                            path = "docs/a.md",
                            line = (int?)3,
                            original_line = 3,
                            in_reply_to_id = (int?)null,
                        },
                    })),
            Route.Get(
                "/repos/acme/api/pulls/30/files",
                () => files ?? Response.Json(
                    new object[]
                    {
                        new
                        {
                            filename = "src/Login.php",
                            status = "modified",
                            additions = 12,
                            deletions = 3,
                        },
                        new
                        {
                            filename = "docs/new.md",
                            previous_filename = "old.md",
                            status = "renamed",
                            additions = 0,
                            deletions = 0,
                        },
                        new
                        {
                            filename = "legacy.php",
                            status = "removed",
                            additions = 0,
                            deletions = 8,
                        },
                    })),
            Route.Get(
                "/repos/acme/api/pulls/30",
                (Request request) => request.GetHeader("Accept") == "application/vnd.github.diff"
                    ? Response.Text(
                        "diff --git a/src/Login.php b/src/Login.php\n--- a/src/Login.php\n+++ b/src/Login.php\n@@ -1 +1 @@\n-old\n+new\n")
                    : Response.Json(
                        new
                        {
                            number = 30,
                            head = new { sha = "def" },
                        })));


    static Dictionary<string, object?>? Content(long number)
    {
        if (number != 30)
            return null;

        var node = FakeGitHub.Node(
            Pr("30") with
            {
                Author = "bob",
                SourceBranch = "feature-bob",
            });
        node["body"] = "## Context";
        return node;
    }


    [Fact]
    public async Task APullRequestIsReadWithItsCommentsThreadsAndFiles()
    {
        await LoginAs();
        await Save();
        FakeRepository();

        var read = (await Get("/api/repositories/api/pull-requests/30")).AssertOk().Json();

        Assert.Equal(
            ("30", "bob", "## Context"),
            (read.GetProperty("number").GetString(), read.GetProperty("author").GetString(),
                read.GetProperty("description").GetString()));
        var comments = read.GetProperty("comments")
            .EnumerateArray()
            .ToList();
        Assert.Equal(
            ["Thanks", "Rename this", "Done", "Why ?", "Please fix"],
            comments.Select(comment => comment.GetProperty("body").GetString()));
        Assert.Equal(
            [null, null, "101", null, null],
            comments.Select(comment => comment.GetProperty("parent").GetString()));
        Assert.Equal(
            [false, true, true, false, false],
            comments.Select(comment => comment.GetProperty("resolved").GetBoolean()));
        Assert.Equal(
            [null, "src/Login.php", "src/Login.php", "docs/a.md", null],
            comments.Select(comment => comment.GetProperty("path").GetString()));
        Assert.Equal(40, comments[2].GetProperty("line").GetInt32());
        var files = read.GetProperty("files")
            .EnumerateArray()
            .ToList();
        Assert.Equal(
            ["src/Login.php", "docs/new.md", "legacy.php"],
            files.Select(file => file.GetProperty("path").GetString()));
        Assert.Equal([null, "old.md", null], files.Select(file => file.GetProperty("previous_path").GetString()));
        Assert.Equal(["modified", "renamed", "removed"], files.Select(file => file.GetProperty("status").GetString()));

        var unresolved = (await Get(
                "/api/repositories/api/pull-requests/30",
                new Dictionary<string, object?> { ["unresolved"] = "1" })).AssertOk()
            .Json();
        Assert.Equal(
            ["Thanks", "Why ?", "Please fix"],
            unresolved.GetProperty("comments")
                .EnumerateArray()
                .Select(comment => comment.GetProperty("body").GetString()));

        Assert.StartsWith(
            "diff --git a/src/Login.php",
            (await Get("/api/repositories/api/pull-requests/30/diff")).AssertOk().Body);
        (await Get("/api/repositories/api/pull-requests/31")).AssertNotFound();
    }


    [Fact]
    public async Task APullRequestIsReadWithoutItsFilesWhenTheTokenCannotReadTheRepository()
    {
        await LoginAs();
        await Save();
        FakeRepository(Response.Json(new { message = "Resource not accessible by personal access token" }, 403));

        var read = (await Get("/api/repositories/api/pull-requests/30")).AssertOk().Json();

        Assert.Equal(5, read.GetProperty("comments").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, read.GetProperty("files").ValueKind);
    }


    [Fact]
    public async Task AnyPullRequestOfARepositoryIsFoundByItsBranchInTheOwner()
    {
        await LoginAs();
        await Save();
        Mock((operation, variables) => operation == "SearchPullRequests"
            ? new
            {
                repository = variables.GetProperty("name").GetString() == "api"
                    ? new
                    {
                        pullRequests = new
                        {
                            nodes = new[] { FakeGitHub.Node(Pr("30") with { Author = "bob" }) },
                        },
                    }
                    : null,
            }
            : null);

        var found = (await Get(
                "/api/repositories/api/pull-requests",
                new Dictionary<string, object?> { ["branch"] = "feature-bob" })).AssertOk()
            .Json();
        var variables = forge.Queries[^1].Variables;
        Assert.Equal(
            ("acme", "api", "feature-bob", 20),
            (variables.GetProperty("owner").GetString(), variables.GetProperty("name").GetString(),
                variables.GetProperty("branch").GetString(), variables.GetProperty("first").GetInt32()));
        Assert.Equal("""["OPEN"]""", variables.GetProperty("states").GetRawText());
        Assert.Equal(
            ["30"],
            found.EnumerateArray().Select(pullRequest => pullRequest.GetProperty("number").GetString()));

        (await Get("/api/repositories/api/pull-requests", new Dictionary<string, object?> { ["state"] = "declined" }))
            .AssertOk();
        Assert.Equal("""["CLOSED"]""", forge.Queries[^1].Variables.GetProperty("states").GetRawText());

        // GitHub never supersedes: only the repository is read
        (await Get("/api/repositories/api/pull-requests", new Dictionary<string, object?> { ["state"] = "superseded" }))
            .AssertOk();
        Assert.False(forge.Queries[^1].Variables.GetProperty("any").GetBoolean());

        (await Get("/api/repositories/other/pull-requests")).AssertNotFound();
    }


    readonly List<(string Path, JsonElement Body)> posted = [];


    Response Posted(Request request, object answer)
    {
        posted.Add((request.Path, JsonDocument.Parse(request.Body).RootElement.Clone()));
        return Response.Json(answer, StatusCode.Created);
    }


    [Fact]
    public async Task APullRequestIsCommentedAndAnswered()
    {
        await LoginAs();
        await Save();
        forge.Open = [Pr("30")];
        await Sync();
        forge.Open = [Pr("30") with { CommentCount = 1 }];
        Mock(
            null,
            Route.Get(
                "/repos/acme/api/pulls/30",
                () => Response.Json(
                    new
                    {
                        number = 30,
                        head = new { sha = "def" },
                    })),
            Route.Post(
                "/repos/acme/api/issues/30/comments",
                (Request request) =>
                    Posted(
                        request,
                        new
                        {
                            id = 201,
                            user = new { login = FakeGitHub.Account },
                            created_at = "2026-12-02T10:00:00Z",
                            body = "Looks good",
                        })),
            Route.Post(
                "/repos/acme/api/pulls/30/comments",
                (Request request) =>
                    Posted(
                        request,
                        new
                        {
                            id = 101,
                            user = new { login = FakeGitHub.Account },
                            created_at = "2026-12-02T10:00:00Z",
                            body = "Rename this",
                            path = "src/Login.php",
                            line = 42,
                        })),
            Route.Post(
                "/repos/acme/api/pulls/30/comments/101/replies",
                (Request request) =>
                    Posted(
                        request,
                        new
                        {
                            id = 102,
                            user = new { login = FakeGitHub.Account },
                            created_at = "2026-12-02T10:00:00Z",
                            body = "Done",
                            path = "src/Login.php",
                            line = 42,
                            in_reply_to_id = 101,
                        })));

        (await PostJson("/api/repositories/api/pull-requests/30/comments", new { body = "Looks good" })).AssertCreated()
            .AssertJson(
                new
                {
                    id = "201",
                    parent = (string?)null,
                    author = FakeGitHub.Account,
                    created = "2026-12-02T10:00:00Z",
                    body = "Looks good",
                    path = (string?)null,
                    line = (long?)null,
                    resolved = false,
                });
        Assert.Equal(
            ("/repos/acme/api/issues/30/comments", """{"body":"Looks good"}"""),
            (posted[0].Path, posted[0].Body.GetRawText()));

        var inline = (await PostJson(
                "/api/repositories/api/pull-requests/30/comments",
                new
                {
                    body = "Rename this",
                    path = "src/Login.php",
                    line = 42,
                })).AssertCreated()
            .Json();
        Assert.Equal(
            """{"body":"Rename this","commit_id":"def","path":"src/Login.php","line":42,"side":"RIGHT"}""",
            posted[1].Body.GetRawText());
        Assert.Equal(
            ("src/Login.php", 42),
            (inline.GetProperty("path").GetString(), inline.GetProperty("line").GetInt32()));

        (await PostJson(
            "/api/repositories/api/pull-requests/30/comments",
            new
            {
                body = "On the whole file",
                path = "src/Login.php",
            })).AssertCreated();
        Assert.Equal(
            """{"body":"On the whole file","commit_id":"def","path":"src/Login.php","subject_type":"file"}""",
            posted[2].Body.GetRawText());

        var reply = (await PostJson(
                "/api/repositories/api/pull-requests/30/comments",
                new
                {
                    body = "Done",
                    parent = "101",
                })).AssertCreated()
            .Json();
        Assert.Equal(
            ("/repos/acme/api/pulls/30/comments/101/replies", """{"body":"Done"}"""),
            (posted[3].Path, posted[3].Body.GetRawText()));
        Assert.Equal("101", reply.GetProperty("parent").GetString());

        // A followed pull request logs its new comments as the user's
        Assert.Equal(1, StoredPullRequest("30").CommentCount);
        var commented = (await History()).Single(line => line.GetProperty("type").GetString() == "pr.commented");
        Assert.Equal(
            ("user", "github"),
            (commented.GetProperty("origin").GetString(), Details(commented)
                .GetProperty("source")
                .GetString()));

        (await PostJson("/api/repositories/api/pull-requests/31/comments", new { body = "Hello" })).AssertNotFound();
    }


    [Fact]
    public async Task AReviewThreadIsResolvedThenReopened()
    {
        await LoginAs();
        await Save();
        var mutations = new List<(string Operation, string Thread)>();
        Mock((operation, variables) =>
        {
            if (operation != "ResolveThread")
                return Threads(operation, Thread("T1", 101, false));

            mutations.Add((operation, variables.GetProperty("id").GetString()!));
            return new { resolveReviewThread = new { thread = new { isResolved = true } } };
        });

        (await PutJson("/api/repositories/api/pull-requests/30/comments/101/resolution", new { resolved = true }))
            .AssertOk()
            .AssertJson(
                new
                {
                    comment = "101",
                    resolved = true,
                });
        (await PutJson("/api/repositories/api/pull-requests/30/comments/101/resolution", new { resolved = false }))
            .AssertOk();
        Assert.Equal([("ResolveThread", "T1"), ("ResolveThread", "T1")], mutations);

        // A reply, or a general comment, has no thread of its own
        (await PutJson("/api/repositories/api/pull-requests/30/comments/102/resolution", new { resolved = true }))
            .AssertNotFound();
        Assert.Equal(2, mutations.Count);
    }


    [Fact]
    public async Task APullRequestIsOpenedOnTheMainBranchThenMarkedReady()
    {
        await LoginAs();
        await Save();
        await Sync();
        var node = FakeGitHub.Node(
            Pr("50") with
            {
                Draft = true,
                SourceBranch = "feature-x",
            });
        Mock(
            (operation, _) => operation switch
            {
                "PullRequest" => new { repository = new { pullRequest = node } },
                "MarkPullRequestReady" => new
                {
                    markPullRequestReadyForReview = new
                    {
                        pullRequest = FakeGitHub.Node(Pr("50") with { SourceBranch = "feature-x" }),
                    },
                },
                _ => null,
            },
            Route.Get("/repos/acme/api", () => Response.Json(new { default_branch = "trunk" })),
            Route.Get("/repos/acme/api/pulls/50/files", () => Response.Json(Array.Empty<object>())),
            Route.Post("/repos/acme/api/pulls", (Request request) => Posted(request, new { number = 50 })));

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
            """{"title":"Add login","head":"feature-x","base":"trunk","body":"## Why","draft":true}""",
            posted[0].Body.GetRawText());
        Assert.Equal(
            ("50", true, "## Why"),
            (created.GetProperty("number").GetString(), created.GetProperty("draft").GetBoolean(),
                created.GetProperty("description").GetString()));
        Assert.Equal(StoredPullRequest("50").Id, created.GetProperty("id").GetInt64());

        var ready = (await PutJson("/api/repositories/api/pull-requests/50/ready")).AssertOk().Json();
        Assert.False(ready.GetProperty("draft").GetBoolean());
        Assert.Equal("PR_50", forge.Queries[^1].Variables.GetProperty("id").GetString());
        Assert.False(StoredPullRequest("50").Draft);
        Assert.Equal(["pr.ready", "pr.opened"], await HistoryTypes());
    }


    [Fact]
    public async Task ARefusedOpeningGivesTheReasonOfGitHub()
    {
        await LoginAs();
        await Save();
        Mock(
            null,
            Route.Post(
                "/repos/acme/api/pulls",
                () => Response.Json(
                    new
                    {
                        message = "Validation Failed",
                        errors = new[] { new { message = "No commits between main and feature-x" } },
                    },
                    StatusCode.UnprocessableContent)));

        var refused = (await PostJson(
                "/api/repositories/api/pull-requests",
                new
                {
                    title = "Add login",
                    source_branch = "feature-x",
                    target_branch = "main",
                })).AssertUnprocessableContent()
            .Json();

        Assert.Equal(
            "Validation Failed: No commits between main and feature-x",
            refused.GetProperty("error").GetString());
    }


    [Fact]
    public async Task WithTwoForgesTheSourceChoosesTheOne()
    {
        await LoginAs();
        await Save();
        (await PutJson(
            "/api/integrations/bitbucket",
            new
            {
                workspace = "team",
                email = "me@example.com",
                token = "bitbucket-token",
            })).AssertOk();
        FakeRepository();
        var bitbucketCalls = 0;
        MockHttp<BitbucketClient>(
            Route.Get(
                "/2.0/repositories/team/api/pullrequests/30",
                () =>
                {
                    bitbucketCalls++;
                    return Response.NotFound();
                }));

        (await Get("/api/repositories/api/pull-requests/30")).AssertUnprocessableContent()
            .AssertJson(new { error = "This workspace has several forges: give source, one of bitbucket, github" });
        (await Get("/api/repositories/api/pull-requests/30", new Dictionary<string, object?> { ["source"] = "gitlab" }))
            .AssertUnprocessableContent();

        Assert.Equal(
            "bob",
            (await Get(
                "/api/repositories/api/pull-requests/30",
                new Dictionary<string, object?> { ["source"] = "github" })).AssertOk()
            .Json()
            .GetProperty("author")
            .GetString());
        (await Get(
            "/api/repositories/api/pull-requests/30",
            new Dictionary<string, object?> { ["source"] = "bitbucket" })).AssertNotFound();
        Assert.Equal(1, bitbucketCalls);

        (await Delete("/api/integrations/bitbucket")).AssertNoContent();
        (await Get("/api/repositories/api/pull-requests/30")).AssertOk();
        (await Get(
                "/api/repositories/api/pull-requests/30",
                new Dictionary<string, object?> { ["source"] = "bitbucket" })).AssertNotFound()
            .AssertJson(new { error = "No bitbucket integration in this workspace" });
    }


    [Fact]
    public async Task OnlyItsOwnPullRequestsGetANewDescriptionOnGitHub()
    {
        await LoginAs();
        await Save();
        var description = "## Why";
        var changes = new List<JsonElement>();
        Mock(
            (operation, variables) => operation switch
            {
                "PullRequest" => new
                {
                    repository = new
                    {
                        pullRequest =
                            new Dictionary<string, object?>(FakeGitHub.Node(Pr("50")))
                            {
                                ["body"] = description,
                            },
                    },
                },
                _ => Threads(operation),
            },
            Route.Get("/repos/acme/api/issues/50/comments", () => Response.Json(Array.Empty<object>())),
            Route.Get("/repos/acme/api/pulls/50/reviews", () => Response.Json(Array.Empty<object>())),
            Route.Get("/repos/acme/api/pulls/50/comments", () => Response.Json(Array.Empty<object>())),
            Route.Get("/repos/acme/api/pulls/50/files", () => Response.Json(Array.Empty<object>())),
            Route.Get(
                "/repos/acme/api/pulls/50",
                () => Response.Json(
                    new
                    {
                        number = 50,
                        user = new { login = FakeGitHub.Account },
                    })),
            Route.Get(
                "/repos/acme/api/pulls/51",
                () => Response.Json(
                    new
                    {
                        number = 51,
                        user = new { login = "bob" },
                    })),
            Route.Patch(
                "/repos/acme/api/pulls/{int:number}",
                (Request request, long number) =>
                {
                    var body = JsonDocument.Parse(request.Body).RootElement.Clone();
                    changes.Add(body);
                    description = body.GetProperty("body").GetString()!;
                    return Response.Json(new { number });
                }));

        var updated = (await PutJson(
                "/api/repositories/api/pull-requests/50/description",
                new { description = "## Context" })).AssertOk()
            .Json();

        Assert.Equal("""{"body":"## Context"}""", changes.Single().GetRawText());
        Assert.Equal("## Context", updated.GetProperty("description").GetString());

        var refused = (await PutJson(
                "/api/repositories/api/pull-requests/51/description",
                new { description = "## Mine" })).AssertUnprocessableContent()
            .Json();
        Assert.StartsWith("This pull request was opened by bob", refused.GetProperty("error").GetString());
        Assert.Single(changes);
    }
}
