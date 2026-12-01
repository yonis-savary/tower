<?php

namespace App\Domain\Event\Types\Sources;

use App\Domain\Event\Types\EventTypeSource;
use App\Domain\LiveHandler\HandlerJson;
use App\Domain\LiveHandler\LiveHandlerService;
use App\Models\LiveHandler;

class LiveHandlerTypes implements EventTypeSource
{
    public static function name(): string
    {
        return 'live_handler';
    }

    public function typesOf(int $workspace): array
    {
        $jsonHandlers = LiveHandler::select()
            ->where('workspace', $workspace)
            ->where('language', LiveHandlerService::LANGUAGE_JSON)
            ->fetch();

        return array_merge([], ...array_map(fn (LiveHandler $handler) => HandlerJson::nextTypesOf($handler->source), $jsonHandlers));
    }
}
