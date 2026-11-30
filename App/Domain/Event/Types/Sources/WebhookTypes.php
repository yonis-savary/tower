<?php

namespace App\Domain\Event\Types\Sources;

use App\Domain\Event\Types\EventTypeSource;
use App\Domain\Webhook\WebhookService;

class WebhookTypes implements EventTypeSource
{
    public function __construct(
        protected WebhookService $webhooks,
    ) {}

    public static function name(): string
    {
        return 'webhook';
    }

    public function typesOf(int $workspace): array
    {
        $types = [];
        foreach ($this->webhooks->listFor($workspace) as $webhook)
            array_push($types, ...$this->webhooks->eventsOf($webhook));

        return $types;
    }
}
