using App.Models;
using App.Requests.Rules;
using Cube.Data;
using Cube.Routines;

namespace App.Domain.Events;

public sealed class ScheduledEventService(EventService events, DateTimeConfiguration dates)
{
    // Oldest first
    public Task<Bunch<ScheduledEvent>> ListFor(long workspace) =>
        ScheduledEvent.Select()
            .Where("workspace", workspace)
            .Order("id", "ASC")
            .ToBunchAsync();

    public async Task<ScheduledEvent?> Find(long workspace, long id) =>
        await ScheduledEvent.FindAsync(id) is { } schedule && schedule.Workspace == workspace ? schedule : null;

    // `runAt` in UTC, null for a recurring schedule
    public Task<ScheduledEvent> Create(long workspace, string name, string type, string payload, string? cron, DateTime? runAt) =>
        WithTiming(new ScheduledEvent
        {
            Workspace = workspace,
            Name = name,
            Type = type,
            Payload = payload,
            Enabled = true,
            CreatedAt = DateTime.UtcNow,
        }, cron, runAt).SaveAsync();

    public Task<ScheduledEvent> Update(ScheduledEvent schedule, string name, string type, string payload, string? cron, DateTime? runAt, bool enabled)
    {
        schedule.Name = name;
        schedule.Type = type;
        schedule.Payload = payload;
        schedule.Enabled = enabled;

        return WithTiming(schedule, cron, runAt).SaveAsync();
    }

    public Task Delete(ScheduledEvent schedule) => ScheduledEvent.DeleteIdAsync(schedule.Id);

    public Task TriggerDue() => TriggerDueAt(DateTime.UtcNow);

    public async Task TriggerDueAt(DateTime moment)
    {
        var minute = Instant.ToMinute(moment);
        var localMinute = dates.ToApplicationTime(minute).DateTime;

        var schedules = await ScheduledEvent.Select()
            .Where("enabled", true)
            .Order("id", "ASC")
            .FetchAsync();

        foreach (var schedule in schedules)
        {
            var runAt = schedule.RunAt is { } date ? Instant.ToMinute(date) : (DateTime?)null;

            // A one-time schedule left behind by a stopped scheduler is dropped, never caught up
            if (runAt < minute)
            {
                schedule.Enabled = false;
                await schedule.SaveAsync();
                continue;
            }

            var isDue = new CronExpression(schedule.Cron).Matches(localMinute) && (runAt is null || runAt == minute);
            if (!isDue)
                continue;

            schedule.LastRunAt = minute;
            schedule.Enabled = runAt is null;
            await schedule.SaveAsync();

            await events.TriggerFromSchedule(schedule.Workspace, schedule.Id, schedule.Name, schedule.Type, schedule.Payload);
        }
    }

    ScheduledEvent WithTiming(ScheduledEvent schedule, string? cron, DateTime? runAt)
    {
        if (runAt is null)
        {
            schedule.Cron = cron!;
            schedule.RunAt = null;
            return schedule;
        }

        var local = dates.ToApplicationTime(runAt.Value);
        schedule.Cron = $"{local.Minute} {local.Hour} {local.Day} {local.Month} *";
        schedule.RunAt = Instant.ToMinute(runAt.Value);
        return schedule;
    }
}
