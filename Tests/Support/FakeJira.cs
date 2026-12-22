using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Cube.Web.Http;
using Cube.Web.Routing;

namespace Tests.Support;

// Jira as Tower reads it, for MockHttp<JiraClient>: two boards, the issues by key as Jira writes them, the worked
// issues and the transitions
public sealed partial class FakeJira
{
    public const string Site = "https://team.atlassian.net";
    public const long Board = 7;
    public const long SecondBoard = 9;

    public static JsonObject Me =>
        new()
        {
            ["accountId"] = "me-123",
            ["displayName"] = "Alice",
            ["avatarUrls"] = new JsonObject { ["24x24"] = "https://avatars.example/alice.png" },
        };

    public static JsonObject Bob =>
        new()
        {
            ["accountId"] = "bob-456",
            ["displayName"] = "Bob",
        };

    public static readonly IReadOnlyDictionary<string, (string Name, string Category)> Statuses =
        new Dictionary<string, (string, string)>
        {
            ["11"] = ("To Do", "new"),
            ["21"] = ("In Progress", "indeterminate"),
            ["22"] = ("In Review", "indeterminate"),
            ["23"] = ("Ready for review", "indeterminate"),
            ["31"] = ("Done", "done"),
            ["32"] = ("Fix", "indeterminate"),
        };

    static readonly IReadOnlyDictionary<string, (JsonObject Attachment, byte[] Body)> Attachments =
        new Dictionary<string, (JsonObject, byte[])>
        {
            ["501"] = (AttachmentOf("501", "mockup.png", "image/png", 4), [0x89, (byte)'P', (byte)'N', (byte)'G']),
            ["502"] = (AttachmentOf("502", "notes.txt", "text/plain", 11), "Hello there"u8.ToArray()),
            ["503"] = (AttachmentOf("503", "video.mp4", "video/mp4", 50_000_000), []),
        };

    public Dictionary<string, JsonObject> Issues { get; } = [];

    // The keys each board lists, one per page
    public List<string> Assigned { get; set; } = [];

    public List<string>? OnSecondBoard { get; set; }

    public Dictionary<string, JsonObject> SubtaskAssignees { get; set; } = [];

    public List<string> Worked { get; set; } = [];

    // Answered to the board and worked issues searches
    public int SearchStatus { get; set; } = 200;

    // What a transition answers, with a 400
    public JsonObject? Refusal { get; set; }

    public string? LastJql { get; private set; }


    public static JsonObject Status(string id) =>
        new()
        {
            ["id"] = id,
            ["name"] = Statuses[id].Name,
            ["statusCategory"] = new JsonObject { ["key"] = Statuses[id].Category },
        };


    public static JsonObject Attachment(string id) => (JsonObject)Attachments[id].Attachment.DeepClone();


    // Assigned to Alice, the account of the token, unless `fields` say otherwise
    public JsonObject Issue(string id, string key, JsonObject? fields = null)
    {
        var all = new JsonObject
        {
            ["summary"] = $"Issue {key}",
            ["status"] = Status("11"),
            ["issuetype"] = new JsonObject { ["name"] = "Story" },
            ["priority"] = new JsonObject { ["name"] = "Medium" },
            ["project"] = new JsonObject { ["name"] = "Platform" },
            ["assignee"] = Me,
        };
        foreach (var (name, value) in fields ?? [])
            all[name] = value?.DeepClone();

        return Issues[key] = new JsonObject
        {
            ["id"] = id,
            ["key"] = key,
            ["fields"] = all,
        };
    }


    public static JsonObject Subtask(string id, string key, string status) =>
        new()
        {
            ["id"] = id,
            ["key"] = key,
            ["fields"] = new JsonObject
            {
                ["summary"] = $"Subtask {key}",
                ["status"] = Status(status),
                ["issuetype"] = new JsonObject { ["name"] = "Sub-task" },
                ["priority"] = new JsonObject { ["name"] = "Low" },
            },
        };


    public static JsonObject StatusChange(string at, string from, string to) =>
        new()
        {
            ["created"] = at,
            ["items"] = new JsonArray(
                new JsonObject
                {
                    ["field"] = "status",
                    ["from"] = from,
                    ["fromString"] = Statuses.TryGetValue(from, out var previous) ? previous.Name : "Open",
                    ["to"] = to,
                    ["toString"] = Statuses[to].Name,
                }),
        };


    public IEnumerable<Route> Routes() =>
    [
        Route.Get("/rest/api/3/myself", () => Response.Json(Me)),
        Route.Get(
            "/rest/api/3/status",
            () => Response.Json(
                new JsonArray(
                [
                    .. Statuses.Keys.Select(Status),
                    new JsonObject
                    {
                        ["id"] = "1",
                        ["name"] = "Open",
                        ["statusCategory"] = new JsonObject { ["key"] = "new" },
                    },
                ]))),
        Route.Get(
            "/rest/api/3/attachment/content/{id}",
            (Request request, string id) => Attachments.TryGetValue(id, out var attachment)
                ? Response.Bytes(attachment.Body, attachment.Attachment["mimeType"]!.GetValue<string>())
                : Response.Json(new { errorMessages = new[] { "Attachment does not exist" } }, 404)),
        Route.Get(
            "/rest/api/3/attachment/{id}",
            (Request request, string id) => Attachments.TryGetValue(id, out var attachment)
                ? Response.Json(attachment.Attachment)
                : Response.Json(new { errorMessages = new[] { "Attachment does not exist" } }, 404)),
        Route.Get(
            "/rest/agile/1.0/board/{int:board}/issue",
            (Request request, long board) =>
            {
                var keys = board == Board ? Assigned : board == SecondBoard ? OnSecondBoard : null;
                if (SearchStatus != 200 || keys is null)
                    return Response.Json(new { }, SearchStatus == 200 ? 404 : SearchStatus);

                LastJql = request.Query["jql"]?.ToString();
                var startAt = int.Parse(request.Query.GetValueOrDefault("startAt")?.ToString() ?? "0");
                JsonNode[] page = startAt < keys.Count ? [Issues[keys[startAt]].DeepClone()] : [];
                return Response.Json(
                    new JsonObject
                    {
                        ["startAt"] = startAt,
                        ["total"] = keys.Count,
                        ["issues"] = new JsonArray(page),
                    });
            }),
        Route.Get(
            "/rest/api/3/search/jql",
            (Request request) =>
            {
                var jql = request.Query["jql"]?.ToString() ?? "";
                if (jql.Contains("DURING"))
                {
                    LastJql = jql;
                    if (SearchStatus != 200)
                        return Response.Json(new { }, SearchStatus);

                    return Response.Json(
                        new JsonObject
                        {
                            ["issues"] = new JsonArray([.. Worked.Select(key => Issues[key].DeepClone())]),
                            ["isLast"] = true,
                        });
                }

                return Response.Json(
                    new JsonObject
                    {
                        ["issues"] = new JsonArray(
                        [
                            .. Number()
                                .Matches(jql)
                                .Select(id => (JsonNode)new JsonObject
                                {
                                    ["id"] = id.Value,
                                    ["fields"] = new JsonObject
                                    {
                                        ["assignee"] = SubtaskAssignees.GetValueOrDefault(id.Value)?.DeepClone(),
                                    },
                                })
                        ]),
                        ["isLast"] = true,
                    });
            }),
        Route.Get(
            "/rest/agile/1.0/board/{int:board}",
            (Request request, long board) => board is Board or SecondBoard
                ? Response.Json(
                    new
                    {
                        id = board,
                        name = $"Board {board}",
                    })
                : Response.Json(new { errorMessages = new[] { "Board does not exist" } }, 404)),
        Route.Get(
            "/rest/agile/1.0/board/{int:board}/configuration",
            () => Response.Json(
                new
                {
                    columnConfig = new
                    {
                        columns = new object[]
                        {
                            new
                            {
                                name = "Backlog",
                                statuses = new[] { new { id = "11" } },
                            },
                            new
                            {
                                name = "In Progress",
                                statuses = new[] { new { id = "21" } },
                            },
                            new
                            {
                                name = "Review",
                                statuses = new[] { new { id = "22" }, new { id = "23" } },
                            },
                            new
                            {
                                name = "Done",
                                statuses = new[] { new { id = "31" }, new { id = "32" } },
                            },
                        },
                    },
                })),
        Route.Get(
            "/rest/agile/1.0/issue/{key}",
            (Request request, string key) => Issues.TryGetValue(key, out var issue)
                ? Response.Json(issue)
                : Response.Json(new { errorMessages = new[] { "Issue does not exist" } }, 404)),
        Route.Get(
            "/rest/api/2/issue/{key}",
            (Request request, string key) => Response.Json(
                new
                {
                    fields = new
                    {
                        description = $"h2. Context\nThe description of {key}",
                        comment = new
                        {
                            comments = new[]
                            {
                                new
                                {
                                    author = new { displayName = "Bob" },
                                    created = "2026-11-10T10:00:00.000+0100",
                                    body = "First remark",
                                },
                            },
                        },
                    },
                })),
        Route.Get(
            "/rest/api/3/issue/{key}/transitions",
            () => Response.Json(
                new JsonObject
                {
                    ["transitions"] = new JsonArray(
                    [
                        .. Statuses.Keys.Select(id => (JsonNode)new JsonObject
                        {
                            ["id"] = id,
                            ["name"] = $"Go {Statuses[id].Name}",
                            ["to"] = Status(id),
                        })
                    ]),
                })),
        Route.Post(
            "/rest/api/3/issue/{key}/transitions",
            (Request request, string key) =>
            {
                if (Refusal is not null)
                    return Response.Json(Refusal, 400);

                var transition = JsonDocument.Parse(request.Body)
                    .RootElement.GetProperty("transition")
                    .GetProperty("id")
                    .GetString()!;
                Issues[key]["fields"]!["status"] = Status(transition);
                return Response.NoContent();
            }),
    ];


    static JsonObject AttachmentOf(string id, string filename, string mimeType, long size) =>
        new()
        {
            ["id"] = id,
            ["filename"] = filename,
            ["mimeType"] = mimeType,
            ["size"] = size,
            ["created"] = "2026-11-10T10:00:00.000+0100",
            ["author"] = new JsonObject { ["displayName"] = "Bob" },
        };


    [GeneratedRegex(@"\d+")]
    private static partial Regex Number();
}
