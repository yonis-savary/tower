namespace App.Domain.Events;

// An event of the history, as queued for the push notifications and the live handlers: `Payload` is a JSON object
public sealed record QueuedEvent(long Workspace, long History, string Event, string Payload);
