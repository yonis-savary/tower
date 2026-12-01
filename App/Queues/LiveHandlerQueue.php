<?php

namespace App\Queues;

use App\Domain\LiveHandler\LiveHandlerRunner;
use Cube\Queue\Queue;

class LiveHandlerQueue extends Queue
{
    public function __construct(
        protected LiveHandlerRunner $runner,
    ) {}

    /**
     * @param string $payload JSON object
     */
    public function __invoke(int $workspace, int $history, string $event, string $payload): bool
    {
        $this->runner->deliver($workspace, $history, $event, $payload);

        return true;
    }
}
