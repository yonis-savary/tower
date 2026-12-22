using System.Globalization;
using App.Models;

namespace App.Domain.Agenda;

// How an agenda item repeats. The item gives the first occurrence: the others start on the days the rule gives, at the
// same time of day, and last as long as it does. Every moment here is a wall time of the application timezone, where
// the days of the rule are counted
public sealed record Recurrence(
    string Frequency,
    int Interval = 1,
    IReadOnlyList<int>? Weekdays = null,
    DateOnly? Until = null)
{
    public const string Daily = "daily";
    public const string Weekly = "weekly";
    public const string Monthly = "monthly";
    public const string Yearly = "yearly";
    public static readonly IReadOnlyList<string> Frequencies = [Daily, Weekly, Monthly, Yearly];

    public const int MaxInterval = 99;

    // Far more periods than a range of the agenda holds: a guard against a rule that never reaches the range
    const int MaxPeriods = 1000;

    // ISO-8601 days of a weekly item, 1 = Monday, sorted; empty otherwise
    public IReadOnlyList<int> Days { get; } = Weekdays ?? [];


    // `startsAt` is the local start of the item
    public static Recurrence? FromValidated(IReadOnlyDictionary<string, object?>? validated, DateTime startsAt)
    {
        if (validated is null)
            return null;

        var frequency = (string)validated["frequency"]!;
        var weekdays = frequency == Weekly
            ? (validated.GetValueOrDefault("weekdays") as IEnumerable<object?> ?? []).Select(Convert.ToInt32).ToList()
            : [];
        // A weekly item without days repeats on the day it starts
        if (frequency == Weekly && weekdays.Count == 0)
            weekdays = [IsoDay(startsAt)];

        return new Recurrence(
            frequency,
            validated.GetValueOrDefault("interval") is { } interval ? Convert.ToInt32(interval) : 1,
            [.. weekdays.Distinct().Order()],
            validated.GetValueOrDefault("until") is string until
                ? DateOnly.ParseExact(until, "yyyy-MM-dd", CultureInfo.InvariantCulture)
                : null);
    }


    public static Recurrence? Of(AgendaItem item) =>
        item.Recurrence is not { } frequency
            ? null
            : new Recurrence(
                frequency,
                (int)item.RecurrenceInterval,
                string.IsNullOrEmpty(item.RecurrenceWeekdays)
                    ? []
                    : [.. item.RecurrenceWeekdays.Split(',').Select(int.Parse)],
                item.RecurrenceUntil);


    public Recurrence WithUntil(DateOnly? until) => new(Frequency, Interval, Days, until);


    // The same rule for a series moved by some days: a weekly item keeps its days relative to its start
    public Recurrence ShiftedBy(int days)
    {
        if (Frequency != Weekly || days % 7 == 0)
            return this;

        return new Recurrence(
            Frequency,
            Interval,
            [.. Days.Select(day => ((day - 1 + days) % 7 + 7) % 7 + 1).Order()],
            Until);
    }


    public bool SameAs(Recurrence other) =>
        Frequency == other.Frequency && Interval == other.Interval && Days.SequenceEqual(other.Days)
        && Until == other.Until;


    public object ToOutput() =>
        new
        {
            frequency = Frequency,
            interval = Interval,
            weekdays = Days,
            until = Until?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        };


    // The starts of the occurrences of an item starting at `first`, that overlap [from, to)
    public IReadOnlyList<DateTime> StartsOverlapping(DateTime first, TimeSpan duration, DateTime from, DateTime to) =>
        [.. StartsBetween(first, from - duration - TimeSpan.FromDays(1), to).Where(start => start + duration > from)];


    // The start of the occurrence of the given day, if the rule has one
    public DateTime? StartOn(DateTime first, DateOnly day)
    {
        var from = day.ToDateTime(TimeOnly.MinValue);
        return StartsBetween(first, from, from.AddDays(1)) is [var start, ..] ? start : null;
    }


    // The starts in [from, to), in order
    public IReadOnlyList<DateTime> StartsBetween(DateTime first, DateTime from, DateTime to)
    {
        var starts = new List<DateTime>();
        // The periods before the one holding `from` are skipped, one more for the rounding
        var period = Math.Max(0, PeriodsBetween(first, from) / Interval - 1);

        for (var periods = 0; periods < MaxPeriods; periods++, period++)
        {
            foreach (var start in StartsOfPeriod(first, period * Interval))
            {
                if (start >= to || (Until is { } until && DateOnly.FromDateTime(start) > until))
                    return starts;

                if (start >= first && start >= from)
                    starts.Add(start);
            }
        }

        return starts;
    }


    // Whole periods (days, weeks, months, years) from the period of `first` to the one of `moment`
    int PeriodsBetween(DateTime first, DateTime moment)
    {
        if (moment <= first)
            return 0;

        return Frequency switch
        {
            Daily => DaysBetween(first, moment),
            Weekly => DaysBetween(WeekOf(first), moment) / 7,
            Monthly => moment.Year * 12 + moment.Month - (first.Year * 12 + first.Month),
            _ => moment.Year - first.Year,
        };
    }


    // The starts of the period `offset` periods after the first one. A month or a year without the day of the first
    // occurrence (a 31st, a 29th of February) has none
    IEnumerable<DateTime> StartsOfPeriod(DateTime first, int offset)
    {
        switch (Frequency)
        {
            case Daily:
                return [first.AddDays(offset)];

            case Weekly:
                var week = WeekOf(first).AddDays(offset * 7);
                return Days.Select(weekday => week.AddDays(weekday - 1));

            case Monthly:
                var months = first.Year * 12 + first.Month - 1 + offset;
                return OnDay(first, months / 12, months % 12 + 1);

            default:
                return OnDay(first, first.Year + offset, first.Month);
        }
    }


    static IEnumerable<DateTime> OnDay(DateTime first, int year, int month) =>
        year is >= 1 and <= 9999 && first.Day <= DateTime.DaysInMonth(year, month)
            ? [new DateTime(year, month, first.Day) + first.TimeOfDay]
            : [];


    public static int IsoDay(DateTime moment) => ((int)moment.DayOfWeek + 6) % 7 + 1;


    // The Monday of the week of `moment`, at its time of day
    static DateTime WeekOf(DateTime moment) => moment.AddDays(-(IsoDay(moment) - 1));


    public static int DaysBetween(DateTime from, DateTime to) => (to.Date - from.Date).Days;
}
