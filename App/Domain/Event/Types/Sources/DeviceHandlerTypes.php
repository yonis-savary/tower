<?php

namespace App\Domain\Event\Types\Sources;

use App\Domain\AccessKey\AccessKeyService;
use App\Domain\AccessKey\Connector\HandlerRules;
use App\Domain\Event\Types\EventTypeSource;

class DeviceHandlerTypes implements EventTypeSource
{
    public function __construct(
        protected AccessKeyService $keys,
    ) {}

    public static function name(): string
    {
        return 'device_handler';
    }

    public function typesOf(int $workspace): array
    {
        $types = [];
        foreach ($this->keys->listFor($workspace) as $key) {
            foreach ($this->keys->handlersOf($key) as $rule) {
                foreach ($rule['next'] as $event) {
                    if (HandlerRules::isLiteralType($event['type']))
                        $types[] = $event['type'];
                }
            }
        }

        return $types;
    }
}
