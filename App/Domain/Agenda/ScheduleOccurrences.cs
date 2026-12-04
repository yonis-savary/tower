using App.Models;
using Cube.Data;
using Cube.Routines;

namespace App.Domain.Agenda;

public sealed class ScheduleOccurrences(DateTimeConfiguration dates)
{
    // [from, to) in UTC, earliest first
    public async Task<IReadOnlyList<ScheduleOccurrence>> Between(IReadOnlyList<long> workspaces, DateTime from, DateTime to)
    {
        var schedules = await ScheduledEvent.Select()
            .Where("workspace", workspaces.Cast<object?>().ToList())
            .Where("enabled", true)
            .Order("id", "ASC")
            .FetchAsync();

        return [.. schedules
            .SelectMany(schedule => OccurrencesOf(schedule, from, to))
            .OrderBy(occurrence => occurrence.At)
            .ThenBy(occurrence => occurrence.Schedule)];
    }

    // The cron is read in the application timezone
    IEnumerable<ScheduleOccurrence> OccurrencesOf(ScheduledEvent schedule, DateTime from, DateTime to)
    {
        if (schedule.RunAt is { } runAt)
        {
            if (from <= runAt && runAt < to)
                yield return Occurrence(schedule, runAt, false, 1);
            yield break;
        }

        if (schedule.Cron.Split(' ', StringSplitOptions.RemoveEmptyEntries) is not [var minute, var hour, var dayOfTheMonth, var month, var dayOfTheWeek])
            yield break;

        // Each field is matched on its own: walking the days, then their hours and minutes, never every minute of the range
        var days = new CronExpression($"0 0 {dayOfTheMonth} {month} {dayOfTheWeek}");
        var hours = ValuesOf(new CronExpression($"0 {hour} * * *"), 24, value => new DateTime(2000, 1, 1, value, 0, 0));
        var minutes = ValuesOf(new CronExpression($"{minute} * * * *"), 60, value => new DateTime(2000, 1, 1, 0, value, 0));
        if (hours.Count == 0 || minutes.Count == 0)
            yield break;

        var localTo = dates.ToApplicationTime(to).DateTime;
        for (var day = dates.ToApplicationTime(from).DateTime.Date; day < localTo; day = day.AddDays(1))
        {
            if (!days.Matches(day))
                continue;

            if (minutes.Count > 1)
            {
                var first = dates.ToUniversalTime(day.AddHours(hours[0]).AddMinutes(minutes[0]));
                if (from <= first && first < to)
                    yield return Occurrence(schedule, first, true, hours.Count * minutes.Count);
                continue;
            }

            foreach (var value in hours)
            {
                var run = dates.ToUniversalTime(day.AddHours(value).AddMinutes(minutes[0]));
                if (from <= run && run < to)
                    yield return Occurrence(schedule, run, false, 1);
            }
        }
    }

    static List<int> ValuesOf(CronExpression expression, int count, Func<int, DateTime> momentOf) =>
        [.. Enumerable.Range(0, count).Where(value => expression.Matches(momentOf(value)))];

    static ScheduleOccurrence Occurrence(ScheduledEvent schedule, DateTime at, bool frequent, int runs) =>
        new(schedule.Id, schedule.Workspace, schedule.Name, schedule.Type, at, frequent, runs);
}
