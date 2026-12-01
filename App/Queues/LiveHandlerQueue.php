<?php

namespace App\Queues;

use App\Domain\LiveHandler\LiveHandlerRunner;
use App\Sandbox\SandboxBusy;
use Cube\Queue\Exceptions\RetryLater;
use Cube\Queue\Queue;

class LiveHandlerQueue extends Queue
{
    public const BUSY_ATTEMPTS = 30;
    public const BUSY_RETRY_SECONDS = 1;

    public function __construct(
        protected LiveHandlerRunner $runner,
    ) {}

    /**
     * @param string $payload JSON object
     */
    public function __invoke(int $workspace, int $history, string $event, string $payload): bool
    {
        try {
            $this->runner->deliver($workspace, $history, $event, $payload, giveUpWhenBusy: $this->attempt() >= self::BUSY_ATTEMPTS);
        } catch (SandboxBusy) {
            throw new RetryLater(self::BUSY_RETRY_SECONDS);
        }

        return true;
    }
}
