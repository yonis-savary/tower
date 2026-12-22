using System.Net.WebSockets;
using System.Text;
using Cube.Helpers;

namespace Tests.Support;

public sealed class RecordingWebSocket : WebSocket
{
    readonly List<string> sent = [];
    WebSocketState state = WebSocketState.Open;

    public IReadOnlyList<IReadOnlyDictionary<string, object?>> Sent =>
        [.. sent.Select(message => (IReadOnlyDictionary<string, object?>)JsonHelpers.Parse(message)!)];

    public string? CloseReason { get; private set; }

    public override WebSocketCloseStatus? CloseStatus => null;

    public override string? CloseStatusDescription => CloseReason;

    public override WebSocketState State => state;

    public override string? SubProtocol => null;


    public override void Abort() => state = WebSocketState.Aborted;


    public override Task CloseAsync(
        WebSocketCloseStatus closeStatus,
        string? statusDescription,
        CancellationToken cancellationToken) =>
        CloseOutputAsync(closeStatus, statusDescription, cancellationToken);


    public override Task CloseOutputAsync(
        WebSocketCloseStatus closeStatus,
        string? statusDescription,
        CancellationToken cancellationToken)
    {
        CloseReason = statusDescription;
        state = WebSocketState.Closed;
        return Task.CompletedTask;
    }


    public override void Dispose()
    {
    }


    public override Task<WebSocketReceiveResult> ReceiveAsync(
        ArraySegment<byte> buffer,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException("A test socket only records what is sent");


    public override Task SendAsync(
        ArraySegment<byte> buffer,
        WebSocketMessageType messageType,
        bool endOfMessage,
        CancellationToken cancellationToken)
    {
        sent.Add(Encoding.UTF8.GetString(buffer));
        return Task.CompletedTask;
    }
}
