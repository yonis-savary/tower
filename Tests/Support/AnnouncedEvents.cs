using System.Text.Json;
using App.Channels;
using Cube.Web.Websockets;

namespace Tests.Support;

public sealed class AnnouncedEvents
{
    readonly List<JsonElement> sent = [];
    readonly Lock sentLock = new();


    public static async Task<AnnouncedEvents> Listen()
    {
        var announced = new AnnouncedEvents();
        await WebsocketRouter.Instance.Configuration.Relay.Subscribe(signal =>
        {
            if (signal.Channel != typeof(DevicesChannel).FullName)
                return Task.CompletedTask;

            var message = JsonDocument.Parse(signal.Payload).RootElement;
            if (message.GetProperty("type").GetString() == "event")
                lock (announced.sentLock)
                    announced.sent.Add(message);
            return Task.CompletedTask;
        });

        return announced;
    }


    public IReadOnlyList<string> Types
    {
        get
        {
            lock (sentLock)
                return [.. sent.Select(message => message.GetProperty("event").GetString()!)];
        }
    }


    public JsonElement PayloadOf(int index)
    {
        lock (sentLock)
            return JsonDocument.Parse(sent[index].GetProperty("payload").GetString()!).RootElement;
    }


    public JsonElement LastPayload => PayloadOf(Types.Count - 1);
}
