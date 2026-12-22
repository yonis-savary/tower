namespace App.Domain.Tasks;

// Waiting in a to do status is not working on it: the span starts when the item first leaves it
public sealed record TimelineSpan(
    DateTime? CreatedAt,
    DateTime? StartedAt,
    DateTime? EndedAt,
    string InitialCategory,
    IReadOnlyList<StatusChange> Changes)
{
    public const string Todo = "todo";
    public const string InProgress = "in_progress";
    public const string Done = "done";


    // `changes` are every known status change, oldest first; `ended` is used when no change says when the item ended.
    // null when the item was not worked on during [start, end[
    public static TimelineSpan? Place(
        IReadOnlyList<StatusChange> changes,
        string category,
        DateTime? created,
        DateTime? ended,
        DateTime start,
        DateTime end)
    {
        var startedAt = changes.FirstOrDefault(change => change.ToCategory != Todo)?.At
                        ?? (category == Todo ? null : created);
        var endedAt = category == Done ? changes.LastOrDefault(change => change.ToCategory == Done)?.At ?? ended : null;

        var inPeriod = changes.Where(change => IsIn(change.At, start, end)).ToList();
        var initial = inPeriod.FirstOrDefault()?.FromCategory ?? category;

        var endedInPeriod = endedAt is { } endedTime && IsIn(endedTime, start, end);
        var inProgressAtStart = initial == InProgress && (startedAt is null || startedAt < end);
        var startedInPeriod = inPeriod.Any(change => change.ToCategory == InProgress);
        if (!endedInPeriod && !inProgressAtStart && !startedInPeriod)
            return null;

        return new TimelineSpan(created, startedAt, endedAt, initial, inPeriod);
    }


    static bool IsIn(DateTime moment, DateTime start, DateTime end) => moment >= start && moment < end;
}
