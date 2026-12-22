using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using App.Channels;
using App.Configuration;
using App.Domain.AccessKeys.Connector;
using App.Domain.Events.Types.Sources;
using App.Models;
using Cube.Core;
using Cube.Web.Http;
using Tests.Support;

namespace Tests.Controllers;

public sealed class AccessKeyControllerTest : TowerTestCase
{
    async Task<JsonElement> CreateKey(string name = "PC bureau", object? handlers = null) =>
        (await PostJson(
            "/api/access-keys",
            handlers is null
                ? new { name }
                : new
                {
                    name,
                    handlers,
                })).AssertCreated()
        .Json();


    static long IdOf(JsonElement created) =>
        created.GetProperty("key")
            .GetProperty("id")
            .GetInt64();


    static string SecretOf(JsonElement created) =>
        created.GetProperty("config")
            .GetProperty("secret")
            .GetString()!;


    static Task<string?> Authorize(Dictionary<string, string> headers) =>
        Inject<DevicesChannel>()
            .Authorize(new Dictionary<string, string>(), new Request("GET", "/devices", headers: headers));


    static Dictionary<string, string> Credentials(JsonElement created) =>
        new()
        {
            [DevicesChannel.HeaderClientId] = created.GetProperty("config")
                .GetProperty("client_id")
                .GetString()!,
            [DevicesChannel.HeaderSecret] = SecretOf(created),
        };


    static object[] Rules() =>
    [
        new
        {
            pattern = "deploy.*",
            run = new[] { "git pull", "make deploy" },
        },
        new
        {
            pattern = "0",
            run = new[] { "backup.sh \"{payload.target}\"" },
            response = new
            {
                mode = "fields",
                fields = new[]
                {
                    new
                    {
                        key = "log",
                        value = "{stdout}",
                    },
                },
            },
            next = new object[]
            {
                new
                {
                    type = "backup.done",
                    payload = new[]
                    {
                        new
                        {
                            key = "code",
                            value = "{exit_code}",
                        },
                    },
                },
                new { type = "{event}.after" },
            },
        },
        new
        {
            pattern = "task.*",
            run = new[] { "notify-send Tower" },
            response = new
            {
                mode = "text",
                text = "notified {payload.title}",
            },
        },
    ];


    static List<string> HandlerNames(JsonElement config) =>
    [
        .. config.GetProperty("handlers")
            .EnumerateObject()
            .Select(handler => handler.Name)
    ];


    [Fact]
    public async Task TheRoutesRequireAuthentication()
    {
        (await Get("/api/access-keys")).AssertUnauthorized();
        (await PostJson("/api/access-keys", new { name = "x" })).AssertUnauthorized();
        (await DeleteJson("/api/access-keys/1")).AssertUnauthorized();
        (await Get("/api/connector")).AssertUnauthorized();
        (await PostJson("/api/devices/an-uuid/disconnect")).AssertUnauthorized();
    }


    [Theory]
    // The page of the browser on the same host gives the scheme, even when the proxy forwards none
    [InlineData("https://tower.example.com", null, "wss://tower.example.com/devices")]
    [InlineData("http://tower.example.com", null, "ws://tower.example.com/devices")]
    [InlineData(null, "https://tower.example.com/access-keys", "wss://tower.example.com/devices")]
    // Another host does not: the proxy decides
    [InlineData("https://elsewhere.example.com", null, "ws://tower.example.com/devices")]
    public async Task TheConfigurationAddressFollowsThePageOfTheBrowser(
        string? origin,
        string? referer,
        string expected)
    {
        await LoginAs();
        var headers = new Dictionary<string, string> { ["Host"] = "tower.example.com" };
        if (origin is not null)
            headers["Origin"] = origin;
        if (referer is not null)
            headers["Referer"] = referer;

        var created = (await PostJson("/api/access-keys", new { name = "PC bureau" }, headers)).AssertCreated().Json();

        Assert.Equal(
            expected,
            created.GetProperty("config")
                .GetProperty("tower_url")
                .GetString());
    }


    [Fact]
    public async Task TheCreationGivesTheSecretOnceAndOnlyStoresItsHash()
    {
        await LoginAs();

        var created = await CreateKey();

        Assert.EndsWith(
            "/devices",
            created.GetProperty("config")
                .GetProperty("tower_url")
                .GetString());
        Assert.Equal(64, SecretOf(created).Length);
        var stored = (await AccessKey.FindAsync(IdOf(created)))!;
        Assert.Equal(
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(SecretOf(created)))),
            stored.SecretHash);

        var listed = (await Get("/api/access-keys")).AssertOk().Json();
        Assert.Equal(
            ["id", "name", "client_id", "listen", "last_used_at", "handlers"],
            listed[0].EnumerateObject().Select(property => property.Name));
        Assert.Equal(0, listed[0].GetProperty("handlers").GetArrayLength());
        Assert.Equal(
            ["*"],
            listed[0]
                .GetProperty("listen")
                .EnumerateArray()
                .Select(pattern => pattern.GetString()));
        Assert.False(created.GetProperty("config").TryGetProperty("handlers", out _));
        Assert.Equal(
            """{"name":"PC bureau"}""",
            History.Select()
                .Where("type", "key.created")
                .First()!.Details);
    }


    [Fact]
    public async Task TheNameIsValidated()
    {
        await LoginAs();

        (await PostJson("/api/access-keys", new { name = "   " })).AssertUnprocessableContent();
        (await PostJson("/api/access-keys", new { name = new string('a', 101) })).AssertUnprocessableContent();
        (await PostJson(
            "/api/access-keys",
            new
            {
                name = "PC",
                listen = new[] { "Deploy" },
            })).AssertUnprocessableContent();
    }


    [Fact]
    public async Task TheListenedEventsChangeWithoutANewSecret()
    {
        await LoginAs();
        var created = await CreateKey();

        var updated = (await PutJson(
                $"/api/access-keys/{IdOf(created)}/listen",
                new { listen = new[] { "deploy.*", "deploy.*", "task.?" } })).AssertOk()
            .Json();

        Assert.Equal(
            ["deploy.*", "task.?"],
            updated.GetProperty("listen")
                .EnumerateArray()
                .Select(pattern => pattern.GetString()));
        Assert.Null(await Authorize(Credentials(created)));
        (await PutJson(
            $"/api/access-keys/{IdOf(created)}/listen",
            new { listen = Enumerable.Range(1, 21).Select(i => $"e{i}") })).AssertUnprocessableContent();
    }


    [Fact]
    public async Task TheKeysAreScopedToTheWorkspace()
    {
        await LoginAs("bob@tower.test");
        var bobsKey = await CreateKey();
        (await Post("/api/auth/logout")).AssertNoContent();
        await LoginAs();

        Assert.Equal(
            0,
            (await Get("/api/access-keys")).AssertOk()
            .Json()
            .GetArrayLength());
        (await DeleteJson($"/api/access-keys/{IdOf(bobsKey)}")).AssertNotFound();
        (await PostJson($"/api/access-keys/{IdOf(bobsKey)}/connector", new { secret = SecretOf(bobsKey) }))
            .AssertNotFound();
        (await PostJson($"/api/access-keys/{IdOf(bobsKey)}/secret")).AssertNotFound();
        Assert.Null((await AccessKey.FindAsync(IdOf(bobsKey)))!.RevokedAt);
    }


    [Fact]
    public async Task TheKeysOfARemovedMemberAreRevoked()
    {
        var bob = await CreateUser("bob@tower.test");
        var alice = await LoginAs();
        var workspace = WorkspaceOf(alice);
        (await PostJson($"/api/workspaces/{workspace.Id}/members", new { email = bob.Email })).AssertOk();
        var alicesKey = await CreateKey("Alice");

        (await Post("/api/auth/logout")).AssertNoContent();
        await LoginAs(bob.Email);
        (await PutJson("/api/workspaces/current", new { workspace = workspace.Id })).AssertOk();
        var bobsKey = await CreateKey("Bob");
        Assert.Null(await Authorize(Credentials(bobsKey)));

        (await Delete($"/api/workspaces/{workspace.Id}/members/{bob.Id}")).AssertNoContent();

        Assert.NotNull(await Authorize(Credentials(bobsKey)));
        Assert.NotNull((await AccessKey.FindAsync(IdOf(bobsKey)))!.RevokedAt);
        Assert.Null(await Authorize(Credentials(alicesKey)));
    }


    [Fact]
    public async Task TheKeysOfADisabledUserStopWorking()
    {
        var alice = await LoginAs();
        var key = await CreateKey();
        Assert.Null(await Authorize(Credentials(key)));

        alice.DisabledAt = DateTime.UtcNow;
        await alice.SaveAsync();

        Assert.NotNull(await Authorize(Credentials(key)));
    }


    [Fact]
    public async Task TheChannelChecksTheCredentials()
    {
        await LoginAs();
        var created = await CreateKey();

        Assert.Null(await Authorize(Credentials(created)));
        Assert.NotNull(await Authorize([]));
        Assert.NotNull(
            await Authorize(
                new Dictionary<string, string>(Credentials(created)) { [DevicesChannel.HeaderSecret] = "wrong" }));
    }


    [Fact]
    public async Task DisconnectingADeviceIsLimitedToTheCurrentWorkspace()
    {
        var signals = await DeviceSignals.Listen();
        var alice = await LoginAs();

        (await PostJson("/api/devices/an-uuid/disconnect")).AssertNoContent();

        var order = signals.OfType("disconnect").Single();
        Assert.Equal("an-uuid", order.GetProperty("uuid").GetString());
        Assert.Equal(WorkspaceOf(alice).Id, order.GetProperty("workspace").GetInt64());
    }


    [Fact]
    public async Task RevokingRefusesTheKeyAndDisconnectsItsDevices()
    {
        var signals = await DeviceSignals.Listen();
        await LoginAs();
        var created = await CreateKey();

        (await DeleteJson($"/api/access-keys/{IdOf(created)}")).AssertNoContent();

        Assert.NotNull(await Authorize(Credentials(created)));
        Assert.Equal(
            0,
            (await Get("/api/access-keys")).AssertOk()
            .Json()
            .GetArrayLength());
        var order = signals.OfType("disconnect").Single();
        Assert.Equal(IdOf(created), order.GetProperty("access_key").GetInt64());
        Assert.Equal("revoked", order.GetProperty("reason").GetString());
        (await DeleteJson($"/api/access-keys/{IdOf(created)}")).AssertNotFound();
    }


    [Fact]
    public async Task ThePreconfiguredConnectorNeedsTheSecret()
    {
        await LoginAs();
        var created = await CreateKey();

        (await PostJson($"/api/access-keys/{IdOf(created)}/connector", new { secret = "wrong" })).AssertNotFound();
    }


    [Fact]
    public async Task WithoutAConnectorInTheImageTheDownloadsAreUnavailable()
    {
        await LoginAs();
        var created = await CreateKey();

        (await Get("/api/connector")).AssertStatus(StatusCode.ServiceUnavailable);
        (await PostJson(
            $"/api/access-keys/{IdOf(created)}/connector",
            new { secret = SecretOf(created) })).AssertStatus(StatusCode.ServiceUnavailable);
        (await PostJson(
            $"/api/access-keys/{IdOf(created)}/download-links",
            new
            {
                secret = SecretOf(created),
                format = "pyz",
            })).AssertStatus(StatusCode.ServiceUnavailable);
    }


    [Fact]
    public async Task TheHandlersAreWrittenInTheConnectorFormat()
    {
        await LoginAs();

        var created = await CreateKey("PC", Rules());

        var handlers = created.GetProperty("key").GetProperty("handlers");
        Assert.Equal(
            ["deploy.*", "0", "task.*"],
            handlers.EnumerateArray().Select(rule => rule.GetProperty("pattern").GetString()));
        Assert.Equal(JsonValueKind.Null, handlers[0].GetProperty("response").ValueKind);
        Assert.Equal(0, handlers[0].GetProperty("next").GetArrayLength());
        Assert.Equal(
            0,
            handlers[1].GetProperty("next")[1]
                .GetProperty("payload")
                .GetArrayLength());

        // As the connector reads it: one command alone, an object per response and payload, the order kept
        var stored = (await AccessKey.FindAsync(IdOf(created)))!.Handlers;
        Assert.Equal(
            """{"deploy.*":{"run":["git pull","make deploy"]},"0":{"run":"backup.sh \"{payload.target}\"","response":{"log":"{stdout}"},"next":[{"type":"backup.done","payload":{"code":"{exit_code}"}},{"type":"{event}.after","payload":{}}]},"task.*":{"run":"notify-send Tower","response":"notified {payload.title}"}}""",
            HandlerRules.ToConnector(HandlerRules.Decode(stored))!.ToJsonString(
                new JsonSerializerOptions
                {
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                }));
        Assert.Equal(["deploy.*", "0", "task.*"], HandlerNames(created.GetProperty("config")));
    }


    [Fact]
    public async Task TheStoredHandlersKeepTheFormatOfPhp()
    {
        await LoginAs();

        var created = await CreateKey(
            "PC",
            new object[]
            {
                new
                {
                    pattern = "task.*",
                    run = new[] { "notify-send" },
                    response = new
                    {
                        mode = "text",
                        text = "done",
                    },
                },
            });

        Assert.Equal(
            """[{"pattern":"task.*","run":["notify-send"],"response":{"mode":"text","text":"done"},"next":[]}]""",
            (await AccessKey.FindAsync(IdOf(created)))!.Handlers);
    }


    [Fact]
    public async Task TheHandlersAreValidated()
    {
        await LoginAs();
        var id = IdOf(await CreateKey());

        object[][] invalid =
        [
            [
                new
                {
                    pattern = "a",
                    run = Array.Empty<string>(),
                }
            ],
            [
                new
                {
                    pattern = "a",
                    run = new[] { "  " },
                }
            ],
            [
                new
                {
                    pattern = "a",
                    run = new[] { "echo \"hello" },
                }
            ],
            [
                new
                {
                    pattern = "a",
                    run = new[] { "echo \\" },
                }
            ],
            [
                new
                {
                    pattern = "Deploy",
                    run = new[] { "x" },
                }
            ],
            [
                new
                {
                    pattern = "a",
                    run = new[] { "x" },
                },
                new
                {
                    pattern = "a",
                    run = new[] { "y" },
                }
            ],
            [
                new
                {
                    pattern = "a",
                    run = new[] { "x" },
                    response = new
                    {
                        mode = "text",
                        text = " ",
                    },
                }
            ],
            [
                new
                {
                    pattern = "a",
                    run = new[] { "x" },
                    response = new
                    {
                        mode = "fields",
                        fields = Array.Empty<object>(),
                    },
                }
            ],
            [
                new
                {
                    pattern = "a",
                    run = new[] { "x" },
                    response = new
                    {
                        mode = "fields",
                        fields = new[]
                        {
                            new
                            {
                                key = "k",
                                value = "1",
                            },
                            new
                            {
                                key = "k",
                                value = "2",
                            },
                        },
                    },
                }
            ],
            [
                new
                {
                    pattern = "a",
                    run = new[] { "x" },
                    next = new[] { new { type = "Not A Type" } },
                }
            ],
            [
                new
                {
                    pattern = "a",
                    run = new[] { "x" },
                    next = Enumerable.Repeat(new { type = "b" }, 11),
                }
            ],
        ];

        foreach (var handlers in invalid)
            (await PutJson($"/api/access-keys/{id}/handlers", new { handlers })).AssertUnprocessableContent();

        Assert.Equal("[]", (await AccessKey.FindAsync(id))!.Handlers);
    }


    [Fact]
    public void ACommandIsSplittableAsShlexWouldSplitIt()
    {
        Assert.True(HandlerRules.IsSplittable("echo 'it''s' \"a \\\" quote\""));
        Assert.True(HandlerRules.IsSplittable("echo 'back\\slash'"));
        Assert.False(HandlerRules.IsSplittable("echo 'open"));
        Assert.False(HandlerRules.IsSplittable("echo \"open 'single'"));
        Assert.False(HandlerRules.IsSplittable("echo \\"));
    }


    [Fact]
    public async Task UpdatingTheHandlersRotatesTheSecret()
    {
        var signals = await DeviceSignals.Listen();
        await LoginAs();
        var created = await CreateKey();
        var id = IdOf(created);

        var updated = (await PutJson($"/api/access-keys/{id}/handlers", new { handlers = Rules() })).AssertOk().Json();

        Assert.NotEqual(SecretOf(created), SecretOf(updated));
        Assert.NotNull(await Authorize(Credentials(created)));
        Assert.Null(await Authorize(Credentials(updated)));
        var order = signals.OfType("disconnect").Single();
        Assert.Equal(id, order.GetProperty("access_key").GetInt64());
        Assert.Equal("secret_rotated", order.GetProperty("reason").GetString());
        Assert.Equal(3, HandlerNames(updated.GetProperty("config")).Count);

        // Back to no rule: the connector refuses an empty section, so there is none
        var cleared = (await PutJson($"/api/access-keys/{id}/handlers", new { handlers = Array.Empty<object>() }))
            .AssertOk()
            .Json();
        Assert.False(cleared.GetProperty("config").TryGetProperty("handlers", out _));
    }


    [Fact]
    public async Task RotatingTheSecretKeepsTheHandlers()
    {
        var signals = await DeviceSignals.Listen();
        await LoginAs();
        var created = await CreateKey("PC", Rules());

        var rotated = (await PostJson($"/api/access-keys/{IdOf(created)}/secret")).AssertOk().Json();

        Assert.NotNull(await Authorize(Credentials(created)));
        Assert.Null(await Authorize(Credentials(rotated)));
        Assert.Equal(
            created.GetProperty("config")
                .GetProperty("handlers")
                .GetRawText(),
            rotated.GetProperty("config")
                .GetProperty("handlers")
                .GetRawText());
        Assert.Equal(
            "secret_rotated",
            signals.OfType("disconnect")
                .Single()
                .GetProperty("reason")
                .GetString());
    }


    [Fact]
    public async Task TheNextEventsOfTheHandlersAreSuggested()
    {
        var alice = await LoginAs();
        await CreateKey("PC", Rules());

        var types = await Inject<DeviceHandlerTypes>().TypesOf(WorkspaceOf(alice).Id);

        Assert.Equal(["backup.done"], types);
    }


    [Fact]
    public async Task ADownloadLinkServesTheConfigurationOnce()
    {
        await LoginAs();
        var created = await CreateKey("PC", Rules());
        var id = IdOf(created);

        (await PostJson(
            $"/api/access-keys/{id}/download-links",
            new
            {
                secret = "wrong",
                format = "json",
            })).AssertNotFound();
        (await PostJson(
            $"/api/access-keys/{id}/download-links",
            new
            {
                secret = SecretOf(created),
                format = "zip",
            })).AssertUnprocessableContent();

        var link = (await PostJson(
                $"/api/access-keys/{id}/download-links",
                new
                {
                    secret = SecretOf(created),
                    format = "json",
                })).AssertCreated()
            .Json();
        var path = link.GetProperty("path").GetString()!;
        Assert.StartsWith("/api/config-links/", path);

        // No session needed
        (await Post("/api/auth/logout")).AssertNoContent();
        var downloaded = (await Get(path)).AssertOk()
            .AssertHeader("Cache-Control", "no-store")
            .AssertHeader(
                "Content-Disposition",
                "attachment; filename=\"tower-config.json\"; filename*=UTF-8''tower-config.json")
            .Json();
        Assert.Equal(SecretOf(created), downloaded.GetProperty("secret").GetString());
        Assert.Equal(["deploy.*", "0", "task.*"], HandlerNames(downloaded));

        (await Get(path)).AssertNotFound();
        (await Get("/api/config-links/unknown")).AssertNotFound();
        Assert.Equal("", ConfigDownload.Select().First()!.Payload);
    }


    [Fact]
    public async Task DownloadLinksExpireAndDieWithTheSecret()
    {
        await LoginAs();
        var created = await CreateKey();
        var id = IdOf(created);
        var secret = SecretOf(created);

        var expired = (await PostJson(
                $"/api/access-keys/{id}/download-links",
                new
                {
                    secret,
                    format = "json",
                })).AssertCreated()
            .Json();
        ConfigDownload.Update()
            .Set("expires_at", DateTime.UtcNow.AddSeconds(-1))
            .Execute();
        (await Get(expired.GetProperty("path").GetString()!)).AssertNotFound();

        var rotated = (await PostJson(
                $"/api/access-keys/{id}/download-links",
                new
                {
                    secret,
                    format = "json",
                })).AssertCreated()
            .Json();
        (await PostJson($"/api/access-keys/{id}/secret")).AssertOk();
        (await Get(rotated.GetProperty("path").GetString()!)).AssertNotFound();
        Assert.Equal(0, ConfigDownload.Select().Count());
    }


    [Fact]
    public async Task ThePurgeDropsTheUsedAndExpiredLinks()
    {
        await LoginAs();
        var created = await CreateKey();
        var id = IdOf(created);
        var secret = SecretOf(created);

        var used = (await PostJson(
                $"/api/access-keys/{id}/download-links",
                new
                {
                    secret,
                    format = "json",
                })).AssertCreated()
            .Json();
        (await Get(used.GetProperty("path").GetString()!)).AssertOk();
        (await PostJson(
            $"/api/access-keys/{id}/download-links",
            new
            {
                secret,
                format = "json",
            })).AssertCreated();

        Inject<ConfigDownloadService>().PurgeExpired();

        Assert.Equal(1, ConfigDownload.Select().Count());
    }


    [Fact]
    public void TheConfigIsEmbeddedInACopyOfTheArchive()
    {
        var source = Path.Combine(Path.GetTempPath(), $"tower-connector-{Guid.NewGuid():N}.pyz");
        try
        {
            using (var zip = ZipFile.Open(source, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(zip.CreateEntry("__main__.py").Open()))
                writer.Write("pass");

            var packager = new ConnectorPackager(new ConnectorConfiguration(source), Inject<DevicesChannel>());
            var bytes = packager.WithEmbeddedConfig(new JsonObject { ["client_id"] = "twr_x" });

            using var result = new ZipArchive(new MemoryStream(bytes));
            Assert.Equal("pass", new StreamReader(result.GetEntry("__main__.py")!.Open()).ReadToEnd());
            Assert.Equal(
                "twr_x",
                JsonNode.Parse(new StreamReader(result.GetEntry("tower_config.json")!.Open()).ReadToEnd())!["client_id"]
                    !.GetValue<string>());

            using var original = ZipFile.OpenRead(source);
            Assert.Null(original.GetEntry("tower_config.json"));
        }
        finally
        {
            File.Delete(source);
        }
    }


    [Fact]
    public async Task ThePreconfiguredConnectorEmbedsTheKey()
    {
        var archive = Path.Combine(Path.GetTempPath(), $"tower-connector-{Guid.NewGuid():N}.pyz");
        try
        {
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
                zip.CreateEntry("__main__.py");
            // The configuration is shared by the tests: this one gets its own copy
            Scope.Current.Provide(
                Cube.Env.Configuration.Configuration.FromSource(new TowerConfiguration())
                    .Add(new ConnectorConfiguration(archive)));
            await LoginAs();
            var created = await CreateKey();

            var downloaded = (await PostJson(
                    $"/api/access-keys/{IdOf(created)}/connector",
                    new { secret = SecretOf(created) })).AssertOk()
                .AssertHeader("Cache-Control", "no-store");

            using var result = new ZipArchive(new MemoryStream(downloaded.Bytes));
            var config = JsonNode.Parse(new StreamReader(result.GetEntry("tower_config.json")!.Open()).ReadToEnd())!;
            Assert.Equal(SecretOf(created), config["secret"]!.GetValue<string>());
            (await Get("/api/connector")).AssertOk()
                .AssertHeader(
                    "Content-Disposition",
                    "attachment; filename=\"tower-connector.pyz\"; filename*=UTF-8''tower-connector.pyz");
        }
        finally
        {
            File.Delete(archive);
        }
    }
}
