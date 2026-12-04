namespace App.Domain.Agenda;

// A run of a scheduled event, `At` in UTC. A schedule running several times an hour gives one `Frequent` occurrence a
// day, at its first run, with its number of `Runs` that day
public sealed record ScheduleOccurrence(long Schedule, long Workspace, string Name, string Type, DateTime At, bool Frequent, int Runs);
