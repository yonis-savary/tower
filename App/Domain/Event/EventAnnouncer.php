<?php

namespace App\Domain\Event;

use App\Channels\DevicesChannel;
use App\Domain\LiveHandler\LiveHandlerService;
use App\Domain\Notification\PushService;

/**
 * Where every event goes once written in the history : to the connected devices, to the
 * browsers of the members who asked for a notification, and to the live handlers listening to it.
 */
class EventAnnouncer
{
    public function __construct(
        protected DevicesChannel $devices,
        protected PushService $push,
        protected LiveHandlerService $liveHandlers,
    ) {}

    /**
     * @param int    $history Its line in the history
     * @param string $payload JSON object
     * @param ?int   $beacon  Only its own configuration receives the event of a beacon : nobody is notified, no live handler runs
     */
    public function announce(int $workspace, int $history, string $event, string $payload, ?int $beacon = null): void
    {
        $this->devices->sendEvent($workspace, $history, $event, $payload, $beacon);
        if (null !== $beacon)
            return;

        $this->push->enqueue($workspace, $history, $event, $payload);
        $this->liveHandlers->enqueue($workspace, $history, $event, $payload);
    }
}
