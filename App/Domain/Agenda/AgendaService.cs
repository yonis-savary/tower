using App.Domain.Events;
using App.Domain.Histories;
using App.Helpers;
using App.Models;
using Cube.Data;
using Cube.Data.Sql;

namespace App.Domain.Agenda;

// Dates are stored in UTC; the days of a recurrence, of an occurrence and of a removed occurrence are those of the
// application timezone
public sealed class AgendaService(
    Database database,
    HistoryService history,
    EventAnnouncer announcer,
    DateTimeConfiguration dates)
{
    public const string UpcomingType = "agenda.item.upcoming";

    // What a change made from an occurrence of a recurring item concerns
    public const string ScopeOccurrence = "occurrence";
    public const string ScopeFollowing = "following";
    public const string ScopeSeries = "series";
    public static readonly IReadOnlyList<string> Scopes = [ScopeOccurrence, ScopeFollowing, ScopeSeries];

    static readonly string[] With = ["participants._user", "exceptions"];


    // The items overlapping [from, to), a recurring item giving one entry per occurrence: a copy of the item with the
    // dates of that occurrence
    public async Task<IReadOnlyList<AgendaItem>> ListIn(
        IReadOnlyList<long> workspaces,
        DateTime from,
        DateTime to,
        IReadOnlyList<long>? participants = null)
    {
        var query = AgendaItem.Select(With)
            .Where("workspace", workspaces.Cast<object?>().ToList())
            .Where("starts_at", to, "<")
            // The occurrences of a recurring item are found once it is read
            .WhereGroup(group => group
                .Where("ends_at", from, ">")
                .Or()
                .Where("recurrence", null, "<>"));

        // An item nobody takes part in concerns everyone, whoever is looked at
        if (participants is not null)
            query.WhereGroup(group => group
                .Where("id", ItemsOf(participants), "IN")
                .Or()
                .Where("id", ItemsOf(), "NOT IN"));

        var entries = new List<AgendaItem>();
        foreach (var item in await query.FetchAsync())
        {
            if (item.IsRecurring)
                entries.AddRange(OccurrencesOf(item, from, to));
            else
                entries.Add(item);
        }

        return [.. entries.OrderBy(entry => entry.StartsAt).ThenBy(entry => entry.Id)];
    }


    static Query ItemsOf(IReadOnlyList<long>? users = null)
    {
        var query = Query.Select("agenda_item_participant").SelectField("item", "agenda_item_participant");
        return users is null
            ? query
            : query.Where("user", users.Cast<object?>().ToList(), table: "agenda_item_participant");
    }


    IEnumerable<AgendaItem> OccurrencesOf(AgendaItem item, DateTime from, DateTime to)
    {
        var first = Local(item.StartsAt);
        var duration = Local(item.EndsAt) - first;
        var excluded = ExcludedDays(item);

        foreach (var start in Recurrence.Of(item)!.StartsOverlapping(first, duration, Local(from), Local(to)))
            if (!excluded.Contains(DateOnly.FromDateTime(start)))
                yield return Occurrence(item, start);
    }


    // The occurrence of a recurring item starting on a day, unless it was removed
    public AgendaItem? OccurrenceOf(AgendaItem item, DateOnly day)
    {
        if (!item.IsRecurring || ExcludedDays(item).Contains(day))
            return null;

        return Recurrence.Of(item)!.StartOn(Local(item.StartsAt), day) is { } start ? Occurrence(item, start) : null;
    }


    // `start` is local
    AgendaItem Occurrence(AgendaItem item, DateTime start)
    {
        var duration = Local(item.EndsAt) - Local(item.StartsAt);
        return item.Occurrence(dates.ToUniversalTime(start), dates.ToUniversalTime(start + duration));
    }


    static HashSet<DateOnly> ExcludedDays(AgendaItem item)
    {
        var series = item.Series;
        var exceptions = series.Exceptions.IsLoaded
            ? series.Exceptions.Values
            : AgendaItemException.Select()
                .Where("item", series.Id)
                .Fetch();

        return [.. exceptions.Select(exception => exception.OccursOn)];
    }


    public async Task<AgendaItem?> Find(IReadOnlyList<long> workspaces, long id) =>
        await AgendaItem.FindAsync(id, With) is { } item && workspaces.Contains(item.Workspace) ? item : null;


    // Null when a participant is not a member of the workspace
    public async Task<AgendaItem?> Create(long workspace, long user, AgendaItemData data)
    {
        if (!await AreMembers(workspace, data.Participants))
            return null;

        var item = await Insert(workspace, user, data);
        await Announce(item, "agenda.item.created", HistoryService.OriginUser, user);

        return item;
    }


    // Without an occurrence, `data` replaces the item and its dates are those of its first occurrence. With one, they
    // are the new dates of that occurrence, and `scope` tells which occurrences change. The answer is the item holding
    // the change: a new one when an occurrence or the following ones are split from their item. Null when a
    // participant is not a member of the workspace
    public async Task<AgendaItem?> Update(
        AgendaItem item,
        long user,
        AgendaItemData data,
        AgendaItem? occurrence = null,
        string scope = ScopeSeries)
    {
        if (!await AreMembers(item.Workspace, data.Participants))
            return null;

        if (occurrence is null)
        {
            var updated = await database.TransactionAsync(_ => Save(item, data));
            await Announce(updated, "agenda.item.updated", HistoryService.OriginUser, user);

            return updated;
        }

        var day = LocalDay(occurrence.StartsAt);
        if (scope == ScopeFollowing && day == LocalDay(item.StartsAt))
            scope = ScopeSeries;

        var changed = await database.TransactionAsync(_ => scope switch
        {
            ScopeOccurrence => Detach(item, user, data, day),
            ScopeFollowing => Split(item, user, data, day),
            _ => MoveSeries(item, data, day),
        });

        await Announce(
            changed,
            "agenda.item.updated",
            HistoryService.OriginUser,
            user,
            scope == ScopeSeries
                ? null
                : new()
                {
                    ["series"] = item.Id,
                    ["occurrence"] = Day(day),
                    ["scope"] = scope,
                });

        return changed;
    }


    // The occurrence becomes an item of its own, which happens once
    async Task<AgendaItem> Detach(AgendaItem item, long user, AgendaItemData data, DateOnly day)
    {
        await new AgendaItemException
        {
            Item = item.Id,
            OccursOn = day,
        }.SaveAsync();

        return await Insert(item.Workspace, user, data with { Recurrence = null }, item.CreatedBy);
    }


    // The item stops the day before the occurrence, a new item starts with it
    async Task<AgendaItem> Split(AgendaItem item, long user, AgendaItemData data, DateOnly day)
    {
        item.RecurrenceUntil = day.AddDays(-1);
        item.UpdatedAt = DateTime.UtcNow;
        await item.SaveAsync();

        var created = await Insert(item.Workspace, user, KeepRule(item, data, day), item.CreatedBy);
        if (created.IsRecurring)
        {
            await MoveExceptions(item, created, day, DaysBetween(day, LocalDay(data.StartsAt)));
            created = (await AgendaItem.FindAsync(created.Id, With))!;
        }

        return created;
    }


    // Every occurrence moves as the given one did: the first one by as many days, all of them to its time
    async Task<AgendaItem> MoveSeries(AgendaItem item, AgendaItemData data, DateOnly day)
    {
        if (data.Recurrence is null)
            return await Save(item, data);

        var days = DaysBetween(day, LocalDay(data.StartsAt));
        var newStart = Local(data.StartsAt);
        var first = Local(item.StartsAt).Date.AddDays(days) + newStart.TimeOfDay;
        var end = first + (Local(data.EndsAt) - newStart);

        var moved = KeepRule(item, data, day) with
        {
            StartsAt = dates.ToUniversalTime(first),
            EndsAt = dates.ToUniversalTime(end),
        };
        await MoveExceptions(item, item, null, days);

        return await Save(item, moved);
    }


    // A rule sent back as the item has it moves with the occurrence: a weekly item moved from Monday to Tuesday then
    // repeats on Tuesdays
    AgendaItemData KeepRule(AgendaItem item, AgendaItemData data, DateOnly day)
    {
        if (data.Recurrence is not { } sent || Recurrence.Of(item) is not { } current)
            return data;

        return sent.WithUntil(current.Until).SameAs(current)
            ? data with
            {
                Recurrence = current.ShiftedBy(DaysBetween(day, LocalDay(data.StartsAt))).WithUntil(sent.Until),
            }
            : data;
    }


    // The removed occurrences from `since` move with the item, by as many days
    static async Task MoveExceptions(AgendaItem from, AgendaItem to, DateOnly? since, int days)
    {
        var exceptions = await AgendaItemException.Select()
            .Where("item", from.Id)
            .FetchAsync();
        await AgendaItemException.Delete()
            .Where("item", from.Id)
            .ExecuteAsync();

        foreach (var exception in exceptions)
        {
            var moved = since is null || exception.OccursOn >= since;
            await new AgendaItemException
            {
                Item = moved ? to.Id : from.Id,
                OccursOn = moved ? exception.OccursOn.AddDays(days) : exception.OccursOn,
            }.SaveAsync();
        }
    }


    // Without an occurrence, the whole item is deleted. With one, `scope` tells which occurrences are
    public async Task Delete(AgendaItem item, long user, AgendaItem? occurrence = null, string scope = ScopeSeries)
    {
        DateOnly? day = occurrence is null ? null : LocalDay(occurrence.StartsAt);
        if (scope == ScopeFollowing && day == LocalDay(item.StartsAt))
            scope = ScopeSeries;

        if (occurrence is null || scope == ScopeSeries)
        {
            await database.TransactionAsync(async _ =>
            {
                await AgendaItemParticipant.Delete()
                    .Where("item", item.Id)
                    .ExecuteAsync();
                await AgendaItemException.Delete()
                    .Where("item", item.Id)
                    .ExecuteAsync();
                await AgendaItem.DeleteIdAsync(item.Id);
            });

            await Announce(item, "agenda.item.deleted", HistoryService.OriginUser, user);
            return;
        }

        if (scope == ScopeOccurrence)
            await new AgendaItemException
            {
                Item = item.Id,
                OccursOn = day!.Value,
            }.SaveAsync();
        else
        {
            item.RecurrenceUntil = day!.Value.AddDays(-1);
            item.UpdatedAt = DateTime.UtcNow;
            await item.SaveAsync();
        }

        await Announce(
            occurrence,
            "agenda.item.deleted",
            HistoryService.OriginUser,
            user,
            new()
            {
                ["occurrence"] = Day(day!.Value),
                ["scope"] = scope,
            });
    }


    public Task AnnounceUpcoming() => AnnounceUpcomingAt(DateTime.UtcNow);


    public async Task AnnounceUpcomingAt(DateTime now)
    {
        var minute = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, DateTimeKind.Utc);
        var workspaces = await Workspace.Select()
            .Where("agenda_reminder_minutes", null, "<>")
            .FetchAsync();

        foreach (var workspace in workspaces)
        {
            var minutes = workspace.AgendaReminderMinutes!.Value;
            var start = minute.AddMinutes(minutes);
            var next = start.AddMinutes(1);

            // An all-day item has no hour to be reminded of
            var items = await AgendaItem.Select(With)
                .Where("workspace", workspace.Id)
                .Where("all_day", false)
                .Where("starts_at", next, "<")
                .WhereGroup(group => group
                    .Where("starts_at", start, ">=")
                    .Or()
                    .Where("recurrence", null, "<>"))
                .Order("id", "ASC")
                .FetchAsync();

            foreach (var item in items)
            {
                if (!item.IsRecurring)
                {
                    await Announce(
                        item,
                        UpcomingType,
                        HistoryService.OriginAgenda,
                        null,
                        new() { ["minutes"] = minutes });
                    continue;
                }

                var day = LocalDay(start);
                if (OccurrenceOf(item, day) is { } occurrence && occurrence.StartsAt >= start
                                                              && occurrence.StartsAt < next)
                    await Announce(
                        occurrence,
                        UpcomingType,
                        HistoryService.OriginAgenda,
                        null,
                        new()
                        {
                            ["minutes"] = minutes,
                            ["occurrence"] = Day(day),
                        });
            }
        }
    }


    public Dictionary<string, object?> PayloadOf(AgendaItem item) =>
        new()
        {
            ["item"] = item.Id,
            ["title"] = item.Title,
            ["starts_at"] = dates.Format(item.StartsAt),
            ["ends_at"] = dates.Format(item.EndsAt),
            ["all_day"] = item.AllDay,
            ["link"] = item.Link,
            ["color"] = item.Color,
            ["recurrence"] = Recurrence.Of(item)?.ToOutput(),
            ["participants"] = item.ParticipantUsers.Select(user => new
                {
                    id = user.Id,
                    email = user.Email,
                })
                .ToList(),
        };


    // The local day an occurrence starts on, which names it
    public DateOnly LocalDay(DateTime moment) => DateOnly.FromDateTime(Local(moment));


    // The author of a series stays the author of the items split from it
    Task<AgendaItem> Insert(long workspace, long user, AgendaItemData data, long? author = null) =>
        Save(
            new AgendaItem
            {
                Workspace = workspace,
                CreatedBy = author ?? user,
                CreatedAt = DateTime.UtcNow,
            },
            data);


    // Inside the transaction of the caller
    static async Task<AgendaItem> Save(AgendaItem item, AgendaItemData data)
    {
        item.Title = data.Title;
        item.Description = data.Description;
        item.StartsAt = data.StartsAt;
        item.EndsAt = data.EndsAt;
        item.AllDay = data.AllDay;
        item.Link = data.Link;
        item.Color = data.Color;
        item.Recurrence = data.Recurrence?.Frequency;
        item.RecurrenceInterval = data.Recurrence?.Interval ?? 1;
        item.RecurrenceWeekdays =
            data.Recurrence is { Days.Count: > 0 } recurrence ? string.Join(',', recurrence.Days) : null;
        item.RecurrenceUntil = data.Recurrence?.Until;
        item.UpdatedAt = DateTime.UtcNow;
        await item.SaveAsync();

        await AgendaItemParticipant.Delete()
            .Where("item", item.Id)
            .ExecuteAsync();
        foreach (var user in data.Participants)
            await new AgendaItemParticipant
            {
                Item = item.Id,
                User = user,
            }.SaveAsync();

        // The removed occurrences mean nothing to an item that happens once
        if (data.Recurrence is null)
            await AgendaItemException.Delete()
                .Where("item", item.Id)
                .ExecuteAsync();

        return (await AgendaItem.FindAsync(item.Id, With))!;
    }


    static async Task<bool> AreMembers(long workspace, IReadOnlyList<long> users)
    {
        if (users.Count == 0)
            return true;

        var members = await WorkspaceMember.Select()
            .Where("workspace", workspace)
            .Where("user", users.Cast<object?>().ToList())
            .CountAsync();

        return members == users.Count;
    }


    async Task Announce(
        AgendaItem item,
        string type,
        string origin,
        long? user,
        Dictionary<string, object?>? details = null)
    {
        var logged = new Dictionary<string, object?>
        {
            ["title"] = item.Title,
            ["item"] = item.Id,
        };
        var payload = PayloadOf(item);
        foreach (var (key, value) in details ?? [])
            logged[key] = payload[key] = value;

        var line = await history.Log(item.Workspace, type, logged, origin, user);
        await announcer.Announce(item.Workspace, line.Id, type, JsonPayload.Of(payload));
    }


    DateTime Local(DateTime moment) => dates.ToApplicationTime(moment).DateTime;


    static int DaysBetween(DateOnly from, DateOnly to) => to.DayNumber - from.DayNumber;


    static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
