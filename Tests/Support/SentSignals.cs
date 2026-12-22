using System.Text.Json;
using App.Channels;
using Cube.Web.Websockets;

namespace Tests.Support;

public sealed class SentSignals
{
    readonly List<JsonElement> sent = [];
    readonly Lock sentLock = new();


    public static async Task<SentSignals> Listen()
    {
        var signals = new SentSignals();
        await WebsocketRouter.Instance.Configuration.Relay.Subscribe(signal =>
        {
            if (signal.Channel != typeof(WorkspaceDevicesChannel).FullName)
                return Task.CompletedTask;

            lock (signals.sentLock)
                signals.sent.Add(JsonDocument.Parse(signal.Payload).RootElement);
            return Task.CompletedTask;
        });

        return signals;
    }


    public IReadOnlyList<JsonElement> OfType(string type)
    {
        lock (sentLock)
            return [.. sent.Where(signal => signal.GetProperty("type").GetString() == type)];
    }
}
