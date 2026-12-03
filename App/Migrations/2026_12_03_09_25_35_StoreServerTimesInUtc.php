<?php

use Cube\Data\Database\Database;
use Cube\Data\Database\Migration\Migration;
use Cube\Data\Database\Migration\Plan;

// Tower ran in UTC : these values hold a time of the application timezone written as is, every other time already is UTC
return new class extends Migration
{
    private const FORMAT = 'Y-m-d H:i:s';

    public function up(Plan $plan, Database $database)
    {
        $local = new DateTimeZone(date_default_timezone_get());
        $utc = new DateTimeZone('UTC');

        $this->convertTimes($database, $local, $utc);
        // Processed from the last day so that a day moved forward never meets the next one in the unique index
        $this->moveExceptionDays($database, $utc, $local, 'DESC');
    }

    public function down(Plan $plan, Database $database)
    {
        $local = new DateTimeZone(date_default_timezone_get());
        $utc = new DateTimeZone('UTC');

        $this->moveExceptionDays($database, $local, $utc, 'ASC');
        $this->convertTimes($database, $utc, $local);
    }

    // The one-time schedules come from the local time of the browser, the all-day items from their local midnights
    private function convertTimes(Database $database, DateTimeZone $from, DateTimeZone $to): void
    {
        foreach ($database->query('SELECT id, run_at FROM scheduled_event WHERE run_at IS NOT NULL') as $schedule)
            $database->exec('UPDATE scheduled_event SET run_at = {} WHERE id = {}', [$this->convert($schedule['run_at'], $from, $to), $schedule['id']]);

        foreach ($database->query('SELECT id, starts_at, ends_at FROM agenda_item WHERE all_day = TRUE') as $item) {
            $database->exec(
                'UPDATE agenda_item SET starts_at = {}, ends_at = {} WHERE id = {}',
                [$this->convert($item['starts_at'], $from, $to), $this->convert($item['ends_at'], $from, $to), $item['id']]
            );
        }
    }

    // The day of a removed occurrence was its day in the timezone the occurrences were computed in
    private function moveExceptionDays(Database $database, DateTimeZone $from, DateTimeZone $to, string $order): void
    {
        $exceptions = $database->query(
            "SELECT agenda_item_exception.id, agenda_item_exception.occurs_on, agenda_item.starts_at
            FROM agenda_item_exception
            JOIN agenda_item ON agenda_item.id = agenda_item_exception.item
            WHERE agenda_item.all_day = FALSE
            ORDER BY agenda_item_exception.occurs_on {$order}"
        );

        foreach ($exceptions as $exception) {
            $timeOfDay = (new DateTimeImmutable($exception['starts_at'], new DateTimeZone('UTC')))->setTimezone($from)->format('H:i:s');
            $start = new DateTimeImmutable("{$exception['occurs_on']} {$timeOfDay}", $from);
            $day = $start->setTimezone($to)->format('Y-m-d');
            if ($day !== $exception['occurs_on'])
                $database->exec('UPDATE agenda_item_exception SET occurs_on = {} WHERE id = {}', [$day, $exception['id']]);
        }
    }

    private function convert(string $time, DateTimeZone $from, DateTimeZone $to): string
    {
        return (new DateTimeImmutable($time, $from))->setTimezone($to)->format(self::FORMAT);
    }
};
