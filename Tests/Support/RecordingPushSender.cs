using App.Infrastructure.Push;
using App.Models;

namespace Tests.Support;

// Never reaches a push service: each send answers the next status given, 201 when there is none
public sealed class RecordingPushSender : PushSender
{
    public List<(string Endpoint, IReadOnlyDictionary<string, object?> Message)> Sent { get; } = [];

    public Queue<int> Statuses { get; } = [];

    public List<int> Waits { get; } = [];


    public override Task<PushResult> Send(PushSubscription subscription, object message)
    {
        Sent.Add((subscription.Endpoint, (IReadOnlyDictionary<string, object?>)message));
        return Task.FromResult(new PushResult(Statuses.TryDequeue(out var status) ? status : 201));
    }


    public override Task Wait(int seconds)
    {
        Waits.Add(seconds);
        return Task.CompletedTask;
    }


    public IReadOnlyList<string?> Titles => [.. Sent.Select(sent => sent.Message["title"] as string)];
}
