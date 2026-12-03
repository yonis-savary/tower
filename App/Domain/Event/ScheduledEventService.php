<?php

namespace App\Domain\Event;

use App\Models\ScheduledEvent;
use App\Requests\Rules\Instant;
use Cube\Data\Bunch;
use Cube\Routine\CronExpression;

class ScheduledEventService
{
    public function __construct(
        protected EventService $events,
    ) {}

    /**
     * @return Bunch<int,ScheduledEvent> Oldest first
     */
    public function listFor(int $workspace): Bunch
    {
        return ScheduledEvent::select()
            ->where('workspace', $workspace)
            ->order('id', 'ASC')
            ->toBunch();
    }

    public function find(int $workspace, int $id): ?ScheduledEvent
    {
        $schedule = ScheduledEvent::find($id);

        return $schedule && $schedule->workspace === $workspace ? $schedule : null;
    }

    public function create(int $workspace, string $name, string $type, string $payload, ?string $cron, ?string $runAt): ScheduledEvent
    {
        $schedule = new ScheduledEvent([
            'workspace' => $workspace,
            'name' => $name,
            'type' => $type,
            'payload' => $payload,
            'enabled' => true,
            'created_at' => new \DateTimeImmutable(),
        ]);

        return $this->applyTiming($schedule, $cron, $runAt)->save();
    }

    public function update(ScheduledEvent $schedule, string $name, string $type, string $payload, ?string $cron, ?string $runAt, bool $enabled): ScheduledEvent
    {
        $schedule->name = $name;
        $schedule->type = $type;
        $schedule->payload = $payload;
        $schedule->enabled = $enabled;

        return $this->applyTiming($schedule, $cron, $runAt)->save();
    }

    public function delete(ScheduledEvent $schedule): void
    {
        ScheduledEvent::deleteId($schedule->id);
    }

    public function triggerDue(): void
    {
        $this->triggerDueAt(new \DateTimeImmutable());
    }

    public function triggerDueAt(\DateTimeImmutable $now): void
    {
        $minute = $now->format('Y-m-d H:i');
        $moment = new \DateTime($minute);

        $schedules = ScheduledEvent::select()
            ->where('enabled', true)
            ->order('id', 'ASC')
            ->fetch();

        foreach ($schedules as $schedule) {
            $runAt = $schedule->run_at?->format('Y-m-d H:i');

            // A one-time schedule left behind by a stopped scheduler is dropped, never caught up
            if (null !== $runAt && $runAt < $minute) {
                $schedule->enabled = false;
                $schedule->save();
                continue;
            }

            $isDue = (new CronExpression($schedule->cron))->matches($moment) && (null === $runAt || $runAt === $minute);
            if (!$isDue)
                continue;

            $schedule->last_run_at = "{$minute}:00";
            $schedule->enabled = null === $runAt;
            $schedule->save();

            $this->events->triggerFromSchedule($schedule->workspace, $schedule->id, $schedule->name, $schedule->type, $schedule->payload);
        }
    }

    private function applyTiming(ScheduledEvent $schedule, ?string $cron, ?string $runAt): ScheduledEvent
    {
        if (null === $runAt) {
            $schedule->cron = $cron;
            $schedule->run_at = null;

            return $schedule;
        }

        $date = new \DateTimeImmutable(Instant::toServerTime($runAt));
        $schedule->cron = sprintf('%d %d %d %d *', $date->format('i'), $date->format('G'), $date->format('j'), $date->format('n'));
        $schedule->run_at = $date->format('Y-m-d H:i:00');

        return $schedule;
    }
}
