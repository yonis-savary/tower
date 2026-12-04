using Cube.Data;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

// Tower ran in UTC: these values hold a time of the application timezone written as is, every other time already is UTC
public sealed class M2026_12_03_092535_StoreServerTimesInUtc : Migration
{
    public override string Name => "2026_12_03_09_25_35_StoreServerTimesInUtc.php";

    public override void Up(Plan plan, Database database)
    {
        var local = DateTimeConfiguration.Resolve().TimeZone;

        ConvertTimes(database, local, TimeZoneInfo.Utc);
        // Processed from the last day so that a day moved forward never meets the next one in the unique index
        MoveExceptionDays(database, TimeZoneInfo.Utc, local, lastDayFirst: true);
    }

    public override void Down(Plan plan, Database database)
    {
        var local = DateTimeConfiguration.Resolve().TimeZone;

        MoveExceptionDays(database, local, TimeZoneInfo.Utc, lastDayFirst: false);
        ConvertTimes(database, TimeZoneInfo.Utc, local);
    }

    // The one-time schedules come from the local time of the browser, the all-day items from their local midnights
    static void ConvertTimes(Database database, TimeZoneInfo from, TimeZoneInfo to)
    {
        foreach (var schedule in database.Query("SELECT id, run_at FROM scheduled_event WHERE run_at IS NOT NULL"))
            database.Exec("UPDATE scheduled_event SET run_at = {} WHERE id = {}", ConvertTime((DateTime)schedule["run_at"]!, from, to), schedule["id"]);

        foreach (var item in database.Query("SELECT id, starts_at, ends_at FROM agenda_item WHERE all_day = TRUE"))
        {
            database.Exec(
                "UPDATE agenda_item SET starts_at = {}, ends_at = {} WHERE id = {}",
                ConvertTime((DateTime)item["starts_at"]!, from, to),
                ConvertTime((DateTime)item["ends_at"]!, from, to),
                item["id"]);
        }
    }

    // The day of a removed occurrence was its day in the timezone the occurrences were computed in
    static void MoveExceptionDays(Database database, TimeZoneInfo from, TimeZoneInfo to, bool lastDayFirst)
    {
        var exceptions = database.Query($"""
            SELECT agenda_item_exception.id, agenda_item_exception.occurs_on, agenda_item.starts_at
            FROM agenda_item_exception
            JOIN agenda_item ON agenda_item.id = agenda_item_exception.item
            WHERE agenda_item.all_day = FALSE
            ORDER BY agenda_item_exception.occurs_on {(lastDayFirst ? "DESC" : "ASC")}
            """);

        foreach (var exception in exceptions)
        {
            var occursOn = DateOnly.FromDateTime((DateTime)exception["occurs_on"]!);
            var timeOfDay = TimeOnly.FromDateTime(ConvertTime((DateTime)exception["starts_at"]!, TimeZoneInfo.Utc, from));
            var day = DateOnly.FromDateTime(ConvertTime(occursOn.ToDateTime(timeOfDay), from, to));
            if (day != occursOn)
                database.Exec("UPDATE agenda_item_exception SET occurs_on = {} WHERE id = {}", day, exception["id"]);
        }
    }

    static DateTime ConvertTime(DateTime time, TimeZoneInfo from, TimeZoneInfo to) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTimeConfiguration.ToUniversalTime(DateTime.SpecifyKind(time, DateTimeKind.Unspecified), from), to);
}
