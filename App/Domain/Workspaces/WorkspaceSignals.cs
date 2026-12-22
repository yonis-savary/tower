using App.Channels;

namespace App.Domain.Workspaces;

// A signal carries no data: the browser reads it again through the API, with its own rights
public sealed class WorkspaceSignals(WorkspaceDevicesChannel channel)
{
    // `history_type`, `history`, `origin`, and for an event `event` and the live handler or the flow that sent it as `source`
    public const string HistoryCreated = "history.created";

    // `history` (the line of the event), `device` (its connection) and `status`
    public const string DeliveryUpdated = "delivery.updated";

    // `token`, `tool`, `ok`
    public const string McpCalled = "mcp.called";

    // `handler`, `run`, `status`

    public static readonly IReadOnlyList<string> Signals = [HistoryCreated, DeliveryUpdated, McpCalled];


    public Task Send(long workspace, string signal, IReadOnlyDictionary<string, object?>? details = null) =>
        channel.Emit(
            new Dictionary<string, object?>(details ?? new Dictionary<string, object?>()) { ["type"] = signal },
            workspace);
}
