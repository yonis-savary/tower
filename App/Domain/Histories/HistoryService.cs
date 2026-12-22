using System.Text;
using App.Domain.Events;
using App.Domain.Workspaces;
using App.Helpers;
using App.Models;
using Cube.Data;
using Cube.Data.Models;
using Cube.Data.Sql;

namespace App.Domain.Histories;

public sealed class HistoryService(WorkspaceSignals signals)
{
    public const string OriginUser = "user";
    public const string OriginDevice = "device";
    public const string OriginIntegration = "integration";
    public const string OriginMcp = "mcp";
    public const string OriginAgenda = "agenda";
    public const string OriginFlow = "flow";

    public const string DeliveryPending = "pending";
    public const string DeliveryRunning = "running";
    public const string DeliveryReceived = "received";
    public const string DeliverySucceeded = "succeeded";
    public const string DeliveryFailed = "failed";

    public static readonly IReadOnlyList<string> DeliveryAnswers =
        [DeliveryRunning, DeliveryReceived, DeliverySucceeded, DeliveryFailed];

    static readonly IReadOnlyList<string> DeliveryFinal = [DeliveryReceived, DeliverySucceeded, DeliveryFailed];

    const int MaxResponseBytes = 65535;

    const int PageSize = 50;


    public async Task<History> Log(
        long workspace,
        string type,
        IReadOnlyDictionary<string, object?>? details = null,
        string origin = OriginUser,
        long? user = null,
        long? task = null,
        IReadOnlyDictionary<string, object?>? signal = null,
        long? parent = null)
    {
        var written = new Dictionary<string, object?>(details ?? new Dictionary<string, object?>());

        // A user acting through an API token is logged with the origin and the name of that token
        var actor = HistoryActor.Instance;
        if (origin == OriginUser && actor.TokenName is { } tokenName)
        {
            origin = actor.Origin;
            written["token"] = tokenName;
        }

        var line = await new History
        {
            Workspace = workspace,
            Type = type,
            Origin = origin,
            User = user,
            Task = task,
            Parent = parent,
            Details = JsonPayload.Of(written),
            CreatedAt = DateTime.UtcNow,
        }.SaveAsync();

        var sent = new Dictionary<string, object?>
        {
            ["history_type"] = type,
            ["history"] = line.Id,
            ["origin"] = origin,
        };
        if (parent is not null)
            sent["parent"] = parent;
        foreach (var (key, value) in signal ?? new Dictionary<string, object?>())
            sent[key] = value;
        await signals.Send(workspace, WorkspaceSignals.HistoryCreated, sent);

        return line;
    }


    // Written before the event is sent: the connector answers with the id of this delivery
    public async Task<EventDelivery> LogDelivery(
        long history,
        string connectionUuid,
        string? hostname,
        string payload,
        long? accessKey = null)
    {
        var delivery = await new EventDelivery
        {
            History = history,
            ConnectionUuid = connectionUuid,
            Hostname = hostname,
            Payload = payload,
            Status = DeliveryPending,
            AccessKey = accessKey,
        }.SaveAsync();

        await SignalDelivery(delivery);
        return delivery;
    }


    // An answer may come after a reconnection: the delivery is matched by the access key, not by the connection
    public async Task<bool> RecordResponse(
        long accessKey,
        long delivery,
        string status,
        long? exitCode = null,
        string? output = null)
    {
        var found = await EventDelivery.FindAsync(delivery);
        if (found is null || found.AccessKey != accessKey || DeliveryFinal.Contains(found.Status))
            return false;

        found.Status = status;
        if (DeliveryFinal.Contains(status))
        {
            found.ExitCode = exitCode;
            found.Response = string.IsNullOrEmpty(output) ? null : TruncateUtf8(output, MaxResponseBytes);
            found.RespondedAt = DateTime.UtcNow;
        }

        await found.SaveAsync();

        await SignalDelivery(found);
        return true;
    }


    // `parent` lists the lines under that one, else the lines of the workspace
    public Task<Bunch<History>> Page(long workspace, long? before = null, long? parent = null) =>
        History.Select()
            .Where("workspace", workspace)
            .Where("parent", parent)
            .When(before is not null, query => query.Where("id", before, "<"))
            .Order("id", "DESC")
            .WithLimit(PageSize)
            .ToBunchAsync();


    // The events sent to the devices: launched by hand, by a quick action or a flow, or brought by an integration
    public Task<Bunch<History>> RecentEvents(long workspace, int limit) =>
        History.Select("eventDeliveries")
            .Where("workspace", workspace)
            .Where("parent", null, table: "history")
            .WhereGroup(group => group
                .Where("type", EventService.HistoryType)
                .Or()
                .Where("type", "pr.%", "LIKE")
                .Or()
                .Where("type", "jira.%", "LIKE"))
            .Order("id", "DESC")
            .WithLimit(limit)
            .ToBunchAsync();


    public async Task<History?> Find(long workspace, long id) =>
        await History.FindAsync(id) is { } line && line.Workspace == workspace ? line : null;


    public Task<Bunch<EventDelivery>> DeliveriesOf(History line) =>
        EventDelivery.Select()
            .Where("history", line.Id)
            .Order("id", "ASC")
            .ToBunchAsync();


    // `type` counts only the children of this type
    public long CountChildren(long line, string? type = null) =>
        History.Select()
            .Where("parent", line)
            .When(type is not null, query => query.Where("type", type))
            .Count();


    // A line goes with its parent, even when younger
    public void PurgeExpired(HistoryConfiguration configuration)
    {
        var limit = DateTime.UtcNow.AddDays(-configuration.RetentionDays);
        var expiredOrTheirChildren = ExpiredLines(limit)
            .Or()
            .Where("parent", ExpiredLines(limit), "IN", "history");
        EventDelivery.Delete()
            .Where("history", expiredOrTheirChildren, "IN")
            .Execute();

        History.Delete()
            .Where("parent", ExpiredLines(limit), "IN")
            .Execute();
        History.Delete()
            .Where("created_at", limit, "<")
            .Execute();
    }


    static Query<Row> ExpiredLines(DateTime limit) =>
        Query.Select("history")
            .SelectField("id", "history")
            .Where("created_at", limit, "<", "history");


    async Task SignalDelivery(EventDelivery delivery)
    {
        if (await History.FindAsync(delivery.History) is not { } line)
            return;

        await signals.Send(
            line.Workspace,
            WorkspaceSignals.DeliveryUpdated,
            new Dictionary<string, object?>
            {
                ["history"] = delivery.History,
                ["device"] = delivery.ConnectionUuid,
                ["status"] = delivery.Status,
            });
    }


    static string TruncateUtf8(string value, int maxBytes)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        if (bytes.Length <= maxBytes)
            return value;

        // Back to the first byte of a character, as mb_strcut() does
        var length = maxBytes;
        while (length > 0 && (bytes[length] & 0xC0) == 0x80)
            length--;

        return Encoding.UTF8.GetString(bytes, 0, length);
    }
}
