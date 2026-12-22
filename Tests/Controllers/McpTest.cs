using System.Text.Json;
using App.Configuration;
using App.Domain.AgentKit;
using App.Models;
using Cube.Core;
using Cube.Env.Configuration;
using Cube.Testing;
using Cube.Web.Http;
using Tests.Support;

namespace Tests.Controllers;

public sealed class McpTest : TowerTestCase
{
    async Task SetMcpAccess(User user, string access)
    {
        var workspace = WorkspaceOf(user);
        workspace.McpAccess = access;
        await workspace.SaveAsync();
    }


    async Task<JsonElement> CreateToken(string scope = "write", int? expiresInDays = null) =>
        (await PostJson(
            "/api/tokens",
            new
            {
                name = "Claude Code",
                scope,
                expires_in_days = expiresInDays,
            })).AssertCreated()
        .Json();


    async Task LogOut() => (await Post("/api/auth/logout")).AssertNoContent();


    Task<ResponseAssert> Mcp(string? token, string method, object? parameters = null) =>
        PostJson(
            "/mcp",
            new
            {
                jsonrpc = "2.0",
                id = 1,
                method,
                @params = parameters ?? new { },
            },
            token is null ? null : new Dictionary<string, string> { ["Authorization"] = $"Bearer {token}" });


    async Task<List<string>> ToolNames(string token) =>
    [
        .. (await Mcp(token, "tools/list")).AssertOk()
        .Json()
        .GetProperty("result")
        .GetProperty("tools")
        .EnumerateArray()
        .Select(tool => tool.GetProperty("name").GetString()!)
    ];


    async Task<JsonElement> CallTool(string token, string name, object? arguments = null) =>
        (await Mcp(
            token,
            "tools/call",
            new
            {
                name,
                arguments = arguments ?? new { },
            })).AssertOk()
        .Json()
        .GetProperty("result");


    static bool IsError(JsonElement result) => result.TryGetProperty("isError", out var error) && error.GetBoolean();


    static string TextOf(JsonElement result) =>
        result.GetProperty("content")[0]
            .GetProperty("text")
            .GetString()!;


    [Fact]
    public async Task TheValueIsOnlyGivenAtCreation()
    {
        (await Get("/api/tokens")).AssertUnauthorized();
        await LoginAs();
        var created = await CreateToken("read", 30);

        Assert.StartsWith("tower_", created.GetProperty("value").GetString());
        var listed = (await Get("/api/tokens")).AssertOk().Json();
        Assert.Equal(1, listed.GetArrayLength());
        Assert.False(listed[0].TryGetProperty("value", out _));
        (await PostJson(
            "/api/tokens",
            new
            {
                name = "",
                scope = "read",
            })).AssertUnprocessableContent();
        (await PostJson(
            "/api/tokens",
            new
            {
                name = "X",
                scope = "admin",
            })).AssertUnprocessableContent();
        (await PostJson(
            "/api/tokens",
            new
            {
                name = "X",
                scope = "read",
                expires_in_days = 0,
            })).AssertUnprocessableContent();
    }


    [Fact]
    public async Task TheEndpointRequiresAValidToken()
    {
        await LoginAs();
        var created = await CreateToken();
        (await Delete($"/api/tokens/{created.GetProperty("token").GetProperty("id").GetInt64()}")).AssertNoContent();
        await LogOut();

        (await Mcp(null, "tools/list")).AssertUnauthorized();
        (await Mcp("tower_unknown", "tools/list")).AssertUnauthorized();
        (await Mcp(created.GetProperty("value").GetString(), "tools/list")).AssertUnauthorized();
    }


    [Fact]
    public async Task InitializeAnswersWithTheServerInfo()
    {
        await LoginAs();
        var token = (await CreateToken()).GetProperty("value").GetString();
        await LogOut();

        var result = (await Mcp(
                token,
                "initialize",
                new
                {
                    protocolVersion = "2025-06-18",
                    capabilities = new { },
                    clientInfo = new
                    {
                        name = "test",
                        version = "1",
                    },
                }))
            .AssertOk()
            .Json()
            .GetProperty("result");
        Assert.Equal(
            "Tower",
            result.GetProperty("serverInfo")
                .GetProperty("name")
                .GetString());
        Assert.Equal("2025-06-18", result.GetProperty("protocolVersion").GetString());
    }


    [Fact]
    public async Task AReadTokenOnlySeesTheReadTools()
    {
        var user = await LoginAs();
        await SetMcpAccess(user, "write");
        var read = (await CreateToken("read")).GetProperty("value").GetString()!;
        var write = (await CreateToken("write")).GetProperty("value").GetString()!;
        await LogOut();

        Assert.Contains("list_tasks", await ToolNames(read));
        Assert.DoesNotContain("create_task", await ToolNames(read));
        Assert.Contains("create_task", await ToolNames(write));
        Assert.True(
            (await Mcp(
                read,
                "tools/call",
                new
                {
                    name = "create_task",
                    arguments = new { title = "Nope" },
                })).Json()
            .TryGetProperty("error", out _));
    }


    [Fact]
    public async Task TheSchemaFollowsThePathAndTheRequestRules()
    {
        var user = await LoginAs();
        await SetMcpAccess(user, "write");
        var token = (await CreateToken()).GetProperty("value").GetString();
        await LogOut();

        var tools = (await Mcp(token, "tools/list")).Json()
            .GetProperty("result")
            .GetProperty("tools")
            .EnumerateArray()
            .ToDictionary(tool => tool.GetProperty("name").GetString()!);
        var move = tools["move_task"];
        Assert.Equal(
            "integer",
            move.GetProperty("inputSchema")
                .GetProperty("properties")
                .GetProperty("task")
                .GetProperty("type")
                .GetString());
        var required = move.GetProperty("inputSchema")
            .GetProperty("required")
            .EnumerateArray()
            .Select(name => name.GetString())
            .ToList();
        Assert.Contains("task", required);
        Assert.Contains("status", required);
        Assert.StartsWith("[write]", move.GetProperty("description").GetString());
        Assert.True(
            tools["list_tasks"]
                .GetProperty("annotations")
                .GetProperty("readOnlyHint")
                .GetBoolean());
    }


    [Fact]
    public async Task ACallActsAsTheUserOnTheWorkspaceOfTheToken()
    {
        var user = await LoginAs();
        await SetMcpAccess(user, "write");
        var token = (await CreateToken()).GetProperty("value").GetString()!;
        await LogOut();

        Assert.False(IsError(await CallTool(token, "create_task", new { title = "Written by an agent" })));
        var task = TaskModel.Select()
            .Where("title", "Written by an agent")
            .First()!;
        Assert.Equal(WorkspaceOf(user).Id, task.Workspace);
        var line = History.Select()
            .Where("type", "task.created")
            .First()!;
        Assert.Equal("mcp", line.Origin);
        Assert.Equal(user.Id, line.User);
        Assert.Contains("Claude Code", line.Details);

        Assert.Contains("Written by an agent", TextOf(await CallTool(token, "list_tasks")));
        var missing = await CallTool(
            token,
            "move_task",
            new
            {
                task = 999999,
                sprint = (long?)null,
                status = "done",
            });
        Assert.True(IsError(missing));
        Assert.Contains("404", TextOf(missing));
    }


    [Fact]
    public async Task AnAgentGivesTheStatusOfATicket()
    {
        var user = await LoginAs();
        await SetMcpAccess(user, "write");
        var task = (await PostJson("/api/tasks", new { title = "Pay again" })).AssertCreated()
            .Json()
            .GetProperty("id")
            .GetInt64();
        var token = (await CreateToken()).GetProperty("value").GetString()!;
        await LogOut();

        var result = await CallTool(
            token,
            "set_ticket_status",
            new
            {
                ticket = task.ToString(),
                text = "Tests en cours",
                state = "working",
            });

        Assert.False(IsError(result), TextOf(result));
        Assert.Equal("Tests en cours", (await TaskModel.FindAsync(task))!.AgentStatus);
        Assert.Contains(
            "Claude Code",
            History.Select()
                .Where("type", "watch.status_changed")
                .First()!.Details);
    }


    [Fact]
    public async Task ABlockedWorkspaceRefusesTokens()
    {
        var user = await LoginAs();
        var token = (await CreateToken()).GetProperty("value").GetString();
        await SetMcpAccess(user, "blocked");
        (await PostJson(
            "/api/tokens",
            new
            {
                name = "X",
                scope = "read",
            })).AssertConflict();
        await LogOut();

        (await Mcp(token, "tools/list")).AssertForbidden();
    }


    [Fact]
    public async Task AWorkspaceOpenToReadingHidesTheWriteToolsOfAWriteToken()
    {
        var user = await LoginAs();
        await SetMcpAccess(user, "read");
        var token = (await CreateToken("write")).GetProperty("value").GetString()!;
        await LogOut();

        Assert.DoesNotContain("create_task", await ToolNames(token));
        Assert.True(
            (await Mcp(
                token,
                "tools/call",
                new
                {
                    name = "create_task",
                    arguments = new { title = "Nope" },
                })).Json()
            .TryGetProperty("error", out _));
        Assert.Null(
            TaskModel.Select()
                .Where("title", "Nope")
                .First());
    }


    [Fact]
    public async Task AnExpiredTokenIsRefused()
    {
        await LoginAs();
        var created = await CreateToken("read", 1);
        await LogOut();

        var token = (await ApiToken.FindAsync(
            created.GetProperty("token")
                .GetProperty("id")
                .GetInt64()))!;
        token.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        await token.SaveAsync();

        (await Mcp(created.GetProperty("value").GetString(), "tools/list")).AssertUnauthorized();
    }


    [Fact]
    public async Task AUseIsRecordedOnTheToken()
    {
        await LoginAs();
        var created = await CreateToken("read");
        await LogOut();

        await ToolNames(created.GetProperty("value").GetString()!);
        Assert.NotNull(
            (await ApiToken.FindAsync(
                created.GetProperty("token")
                    .GetProperty("id")
                    .GetInt64()))!.LastUsedAt);
    }


    [Fact]
    public async Task OnlyItsOwnerRevokesAToken()
    {
        var alice = await LoginAs("alice@tower.test");
        var workspace = WorkspaceOf(alice).Id;
        var id = (await CreateToken()).GetProperty("token")
            .GetProperty("id")
            .GetInt64();
        var bob = await CreateUser("bob@tower.test");
        (await PostJson($"/api/workspaces/{workspace}/members", new { email = bob.Email })).AssertOk();
        await LogOut();

        await LoginAs("bob@tower.test");
        (await PutJson("/api/workspaces/current", new { workspace })).AssertOk();
        Assert.Equal(
            0,
            (await Get("/api/tokens")).AssertOk()
            .Json()
            .GetArrayLength());
        Assert.Equal(
            1,
            (await Get("/api/tokens/workspace")).AssertOk()
            .Json()
            .GetArrayLength());
        (await Delete($"/api/tokens/{id}")).AssertNotFound();
        Assert.NotNull(await ApiToken.FindAsync(id));
    }


    [Fact]
    public async Task ARemovedMemberLosesTheirTokens()
    {
        var alice = await LoginAs("alice@tower.test");
        var workspace = WorkspaceOf(alice).Id;
        var bob = await CreateUser("bob@tower.test");
        (await PostJson($"/api/workspaces/{workspace}/members", new { email = bob.Email })).AssertOk();
        await LogOut();

        await LoginAs("bob@tower.test");
        (await PutJson("/api/workspaces/current", new { workspace })).AssertOk();
        var token = (await CreateToken("read")).GetProperty("value").GetString();
        await LogOut();

        await LoginAs("alice@tower.test");
        (await Delete($"/api/workspaces/{workspace}/members/{bob.Id}")).AssertNoContent();
        Assert.Equal(
            0,
            (await Get("/api/tokens/workspace")).AssertOk()
            .Json()
            .GetArrayLength());
        await LogOut();

        (await Mcp(token, "tools/list")).AssertUnauthorized();
    }


    [Fact]
    public async Task ANotificationIsAcceptedAndAGetRefused()
    {
        await LoginAs();
        var token = (await CreateToken("read")).GetProperty("value").GetString();
        await LogOut();
        var headers = new Dictionary<string, string> { ["Authorization"] = $"Bearer {token}" };

        (await PostJson(
            "/mcp",
            new
            {
                jsonrpc = "2.0",
                method = "notifications/initialized",
            },
            headers)).AssertStatus(StatusCode.Accepted);
        (await Get("/mcp", headers: headers)).AssertMethodNotAllowed();
        Assert.Equal(
            -32601,
            (await Mcp(token, "resources/list")).AssertOk()
            .Json()
            .GetProperty("error")
            .GetProperty("code")
            .GetInt32());
    }


    [Fact]
    public async Task AnAgentReadsTheGuidelinesAsText()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(directory!.FullName, "Agents")))
            directory = directory.Parent;
        Scope.Current.Provide(
            Configuration.FromSource(new TowerConfiguration())
                .Add(new AgentKitConfiguration(Path.Combine(directory.FullName, "Agents"))));
        await LoginAs();
        var token = (await CreateToken("read")).GetProperty("value").GetString()!;
        await LogOut();

        Assert.StartsWith(
            "# Tower",
            TextOf(await CallTool(token, "get_agent_kit_file", new { name = "tower_guidelines" })));
    }


    [Fact]
    public async Task AnAgentWritesAFlowButNeverDeletesIt()
    {
        var user = await LoginAs();
        await SetMcpAccess(user, "write");
        var token = (await CreateToken()).GetProperty("value").GetString()!;
        await LogOut();

        Assert.DoesNotContain("delete_flow", await ToolNames(token));
        Assert.Contains("action.emit", TextOf(await CallTool(token, "get_flow_catalog")));

        var graph = JsonSerializer.Serialize(
            new
            {
                nodes = new object[]
                {
                    new
                    {
                        id = "start",
                        type = "event.received",
                        position = new
                        {
                            x = 0,
                            y = 0,
                        },
                        inputs = new { pattern = "pr.*" },
                    },
                    new
                    {
                        id = "emit",
                        type = "action.emit",
                        position = new
                        {
                            x = 0,
                            y = 0,
                        },
                        inputs = new { type = "deploy.requested" },
                    },
                },
                edges = new object[]
                {
                    new
                    {
                        source = "start",
                        source_pin = "then",
                        target = "emit",
                        target_pin = "exec",
                    },
                },
            });
        var created = await CallTool(
            token,
            "create_flow",
            new
            {
                name = "Deploys",
                graph,
            });
        Assert.False(IsError(created));
        var flow = JsonDocument.Parse(TextOf(created))
            .RootElement.GetProperty("id")
            .GetInt64();

        Assert.False(
            IsError(
                await CallTool(
                    token,
                    "update_flow",
                    new
                    {
                        flow,
                        name = "Deploys on PR",
                        graph,
                        enabled = false,
                    })));
        Assert.Contains("Deploys on PR", TextOf(await CallTool(token, "get_flow", new { flow })));
        Assert.False((await Flow.FindAsync(flow))!.Enabled);
        Assert.False(
            IsError(
                await CallTool(
                    token,
                    "run_flow",
                    new
                    {
                        flow,
                        type = "pr.opened",
                    })));
        Assert.False(IsError(await CallTool(token, "list_flow_runs", new { flow })));
        Assert.True(
            IsError(
                await CallTool(
                    token,
                    "create_flow",
                    new
                    {
                        name = "Broken",
                        graph = "{\"nodes\": [{\"id\": \"n1\", \"type\": \"action.mail\"}]}",
                    })));
    }


    [Fact]
    public async Task ATokenOnlyListsTheFlowSecretsOfItsWorkspace()
    {
        var user = await LoginAs();
        await SetMcpAccess(user, "write");
        var workspace = WorkspaceOf(user).Id;
        var other = (await PostJson("/api/workspaces", new { name = "Perso" })).AssertCreated()
            .Json()
            .GetProperty("id")
            .GetInt64();
        (await PutJson("/api/workspaces/current", new { workspace })).AssertOk();
        var token = (await CreateToken()).GetProperty("value").GetString()!;
        await LogOut();

        Assert.False(IsError(await CallTool(token, "list_workspace_flow_secrets", new { workspace })));
        Assert.True(IsError(await CallTool(token, "list_workspace_flow_secrets", new { workspace = other })));
    }
}
