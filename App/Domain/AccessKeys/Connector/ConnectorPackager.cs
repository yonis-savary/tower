using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using App.Channels;
using App.Models;
using Cube.Web.Http;

namespace App.Domain.AccessKeys.Connector;

public sealed class ConnectorPackager(ConnectorConfiguration configuration, DevicesChannel channel)
{
    const string EmbeddedConfig = "tower_config.json";

    // As PHP wrote it with JSON_PRETTY_PRINT | JSON_UNESCAPED_SLASHES | JSON_UNESCAPED_UNICODE
    static readonly JsonSerializerOptions FileOptions = new()
    {
        WriteIndented = true,
        IndentSize = 4,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public bool IsAvailable => File.Exists(configuration.ArchivePath);

    public string ArchivePath => configuration.ArchivePath;


    // The websockets are served on the HTTP port: the connector reaches Tower at the address the browser used
    public string WebsocketUrl(Request request) =>
        $"{(IsSecure(request) ? "wss" : "ws")}://{request.GetHeader("Host")}{channel.Route}";


    // The page that asked tells the scheme the browser reached this host with, whatever the reverse proxy
    // forwards: it is read only when it names the same host, else the X-Forwarded-Proto of the proxy decides
    static bool IsSecure(Request request)
    {
        var host = request.GetHeader("Host");
        foreach (var page in new[] { request.GetHeader("Origin"), request.GetHeader("Referer") })
        {
            if (Uri.TryCreate(page, UriKind.Absolute, out var address) && address.Scheme is "http" or "https"
                                                                       && string.Equals(
                                                                           address.Authority,
                                                                           host,
                                                                           StringComparison.OrdinalIgnoreCase))
                return address.Scheme == "https";
        }

        return request.IsSecure;
    }


    // The handlers edited in Tower are written in, if there are any
    public JsonObject ConfigFor(AccessKey key, string secret, string towerUrl)
    {
        var config = new JsonObject
        {
            ["tower_url"] = towerUrl,
            ["client_id"] = key.ClientId,
            ["secret"] = secret,
        };

        if (HandlerRules.ToConnector(HandlerRules.Decode(key.Handlers)) is { } handlers)
            config["handlers"] = handlers;

        return config;
    }


    // The configuration, as written in `tower-config.json` and inside a preconfigured connector
    public static string Encode(JsonObject config) => config.ToJsonString(FileOptions);


    // The bytes of an archive that needs no configuration file: a copy, built in memory, the source stays untouched
    public byte[] WithEmbeddedConfig(JsonObject config)
    {
        using var copy = new MemoryStream();
        using (var source = File.OpenRead(configuration.ArchivePath))
            source.CopyTo(copy);

        using (var archive = new ZipArchive(copy, ZipArchiveMode.Update, leaveOpen: true))
        {
            archive.GetEntry(EmbeddedConfig)?.Delete();
            using var writer = new StreamWriter(archive.CreateEntry(EmbeddedConfig).Open());
            writer.Write(Encode(config));
        }

        return copy.ToArray();
    }
}
