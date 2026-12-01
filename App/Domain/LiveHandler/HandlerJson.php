<?php

namespace App\Domain\LiveHandler;

use App\Domain\AccessKey\AccessKeyService;
use App\Domain\AccessKey\Connector\HandlerRules;
use App\Domain\Event\EventService;

class HandlerJson
{
    private const HANDLER_KEYS = ['run', 'response', 'next'];

    public static function errorOf(string $source): ?string
    {
        try {
            $handlers = json_decode($source, false, 32, JSON_THROW_ON_ERROR);
        } catch (\JsonException $error) {
            return "the source is not valid JSON : {$error->getMessage()}";
        }

        if (!$handlers instanceof \stdClass || [] === get_object_vars($handlers))
            return 'the source must be a JSON object of event patterns';
        if (count(get_object_vars($handlers)) > HandlerRules::MAX_RULES)
            return 'the source lists '.HandlerRules::MAX_RULES.' patterns at most';

        foreach (get_object_vars($handlers) as $pattern => $handler) {
            if (1 !== preg_match(AccessKeyService::LISTEN_PATTERN, (string) $pattern))
                return "pattern \"{$pattern}\" must be made of lowercase letters, digits, dots, dashes, underscores, * and ?";
            if ($error = self::handlerError((string) $pattern, $handler))
                return $error;
        }

        return null;
    }

    /**
     * @return list<string>
     */
    public static function nextTypesOf(string $source): array
    {
        $handlers = json_decode($source);
        if (!$handlers instanceof \stdClass)
            return [];

        $types = [];
        foreach (get_object_vars($handlers) as $handler) {
            $next = $handler instanceof \stdClass ? ($handler->next ?? []) : [];
            foreach ($next instanceof \stdClass ? [$next] : (array) $next as $event) {
                $type = $event->type ?? null;
                if (is_string($type) && HandlerRules::isLiteralType($type))
                    $types[] = $type;
            }
        }

        return $types;
    }

    private static function handlerError(string $pattern, mixed $handler): ?string
    {
        $handler = $handler instanceof \stdClass ? $handler : (object) ['run' => $handler];
        $unknown = array_diff(array_keys(get_object_vars($handler)), self::HANDLER_KEYS);
        if ($unknown)
            return "\"{$pattern}\" has unknown keys ".implode(', ', $unknown).', expected run, response or next';

        $commands = is_string($handler->run ?? null) ? [$handler->run] : ($handler->run ?? null);
        if (!is_array($commands) || [] === $commands || count($commands) > HandlerRules::MAX_COMMANDS)
            return "\"{$pattern}\" must run a command or a list of 1 to ".HandlerRules::MAX_COMMANDS.' commands';
        foreach ($commands as $command) {
            if (!is_string($command) || '' === trim($command) || mb_strlen($command) > HandlerRules::MAX_COMMAND_LENGTH || !HandlerRules::isSplittable($command))
                return "\"{$pattern}\" has a command that is empty, longer than ".HandlerRules::MAX_COMMAND_LENGTH.' characters, or with a quote left open';
        }

        $next = $handler->next ?? [];
        $next = $next instanceof \stdClass ? [$next] : $next;
        if (!is_array($next) || count($next) > EventService::MAX_NEXT_EVENTS)
            return "\"{$pattern}\" : next must be an event or a list of ".EventService::MAX_NEXT_EVENTS.' events at most';
        foreach ($next as $event) {
            $keys = $event instanceof \stdClass ? array_keys(get_object_vars($event)) : null;
            if (null === $keys || [] !== array_diff($keys, ['type', 'payload']) || !is_string($event->type ?? null) || !HandlerRules::isEventType($event->type))
                return "\"{$pattern}\" : each next event is {\"type\": \"lowercase.words\", \"payload\": {...}}";
            if (isset($event->payload) && !$event->payload instanceof \stdClass)
                return "\"{$pattern}\" : the payload of next event \"{$event->type}\" must be an object";
        }

        return null;
    }
}
