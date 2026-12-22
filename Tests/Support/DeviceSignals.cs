using System.Text.Json;
using App.Channels;
using Cube.Web.Websockets;

namespace Tests.Support;

// What is emitted to the devices: the events, and the orders to disconnect
public sealed class DeviceSignals
{
    readonly List<JsonElement> sent = [];
    readonly Lock sentLock = new();


    public static async Task<DeviceSignals> Listen()
    {
        var signals = new DeviceSignals();
        await WebsocketRouter.Instance.Configuration.Relay.Subscribe(signal =>
        {
            if (signal.Channel != typeof(DevicesChannel).FullName)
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
