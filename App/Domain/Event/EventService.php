<?php

namespace App\Domain\Event;

use App\Domain\AccessKey\Connector\ConnectorConfiguration;
use App\Domain\Event\Types\EventTypeSource;
use App\Domain\History\HistoryService;
use App\Models\AccessKey;
use App\Models\Beacon;
use App\Models\EventDelivery;
use App\Models\History;
use App\Models\LiveHandler;
use App\Models\QuickAction;
use App\Requests\TriggerEventRequest;
use Cube\Data\Bunch;
use Cube\Env\Logger\Logger;

class EventService
{
    public const HISTORY_TYPE = 'event.triggered';
    public const MAX_NEXT_EVENTS = 10;
    // Live handlers run on Tower itself : a loop between two of them must end
    public const MAX_LIVE_HANDLER_CHAIN = 5;

    public function __construct(
        protected EventAnnouncer $announcer,
        protected HistoryService $history,
        protected ConnectorConfiguration $connector,
    ) {}

    /**
     * Writes an event launched by a user in the history and announces it to the devices and the browsers of the workspace.
     */
    public function triggerAsUser(int $workspace, int $user, string $type, string $payload): History
    {
        $line = $this->history->log($workspace, self::HISTORY_TYPE, ['event' => $type, 'payload' => json_decode($payload)], user: $user, signal: ['event' => $type]);

        $this->announcer->announce($workspace, $line->id, $type, $payload);

        return $line;
    }

    /**
     * Same as an event launched by a user, but brought by a call to a webhook of the workspace, or of one of its beacons.
     */
    public function triggerFromWebhook(int $workspace, int $webhook, string $webhookName, string $type, string $payload, ?Beacon $beacon = null): History
    {
        $line = $this->history->log($workspace, self::HISTORY_TYPE, ['event' => $type, 'payload' => json_decode($payload), 'webhook' => $webhookName], HistoryService::ORIGIN_WEBHOOK, signal: ['event' => $type, 'source' => $webhook], parent: $beacon?->history);

        $this->announcer->announce($workspace, $line->id, $type, $payload, $beacon?->id);

        return $line;
    }

    public function triggerFromSchedule(int $workspace, int $schedule, string $scheduleName, string $type, string $payload): History
    {
        $line = $this->history->log($workspace, self::HISTORY_TYPE, ['event' => $type, 'payload' => json_decode($payload), 'schedule' => $scheduleName], HistoryService::ORIGIN_SCHEDULE, signal: ['event' => $type, 'source' => $schedule]);

        $this->announcer->announce($workspace, $line->id, $type, $payload);

        return $line;
    }

    /**
     * The event types already used in a workspace, by source, to suggest while typing one.
     *
     * @return list<array{source: string, types: list<string>}> Each type once per source, sorted
     */
    public function suggestedTypes(int $workspace): array
    {
        $suggestions = [];
        foreach (Bunch::fromImplements(EventTypeSource::class) as $source) {
            $types = array_values(array_unique($source->typesOf($workspace)));
            if (!$types)
                continue;

            sort($types);
            $suggestions[] = ['source' => $source::name(), 'types' => $types];
        }

        return $suggestions;
    }

    /**
     * The events a connector described in its final answer, as `next` : it only sends those of the
     * handlers that succeeded. A chain never goes on to the type of the event it answers ; longer
     * loops are the business of whoever writes the handlers. The events answered by the configuration
     * of a beacon stay in that beacon, and stop with it.
     *
     * @param list<array{type: string, payload?: array<string,mixed>}> $next
     */
    public function triggerNext(int $delivery, array $next): void
    {
        if (!$this->connector->allowNextEvents)
            return;

        $found = EventDelivery::find($delivery);
        if (!$found || !in_array($found->status, [HistoryService::DELIVERY_SUCCEEDED, HistoryService::DELIVERY_FAILED], true) || !$answered = History::find($found->history))
            return;

        $beacon = $this->beaconOf($found);
        if ($beacon?->isExpired())
            return;

        $answeredType = $this->eventTypeOf($answered);
        foreach ($next as $event) {
            if ($event['type'] === $answeredType) {
                Logger::getInstance()->warning('A connector answered {type} with the same event as next, ignored', ['type' => $answeredType, 'delivery' => $delivery]);
                continue;
            }

            $this->triggerFromDevice($answered, $found, $event['type'], json_encode((object) ($event['payload'] ?? []), JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES), $beacon);
        }
    }

    /**
     * @param list<mixed> $next
     */
    public function triggerFromLiveHandler(LiveHandler $handler, History $answered, array $next): void
    {
        $answeredType = $this->eventTypeOf($answered);
        if ($next && $this->liveHandlerChainLength($answered) >= self::MAX_LIVE_HANDLER_CHAIN) {
            Logger::getInstance()->warning('Live handler {handler} answered a chain of {max} live handlers, its next events are ignored', ['handler' => $handler->id, 'max' => self::MAX_LIVE_HANDLER_CHAIN]);

            return;
        }

        foreach (array_slice($next, 0, self::MAX_NEXT_EVENTS) as $event) {
            $type = is_array($event) ? ($event['type'] ?? null) : null;
            $payload = json_encode((object) (is_array($event['payload'] ?? null) ? $event['payload'] : []), JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES);
            $valid = is_string($type) && TriggerEventRequest::typeRule()->validate($type)->isValid() && TriggerEventRequest::eventRules()['payload']->validate($payload)->isValid();
            if (!$valid || $type === $answeredType) {
                Logger::getInstance()->warning('Live handler {handler} answered {answered} with an invalid next event, or the same type, ignored', ['handler' => $handler->id, 'answered' => $answeredType]);
                continue;
            }

            $details = ['event' => $type, 'payload' => json_decode($payload), 'handler' => $handler->name, 'answering' => $answered->id];
            $line = $this->history->log($handler->workspace, self::HISTORY_TYPE, $details, HistoryService::ORIGIN_LIVE_HANDLER, signal: ['event' => $type, 'source' => $handler->id]);
            $this->announcer->announce($handler->workspace, $line->id, $type, $payload);
        }
    }

    private function liveHandlerChainLength(History $line): int
    {
        $length = 0;
        while (HistoryService::ORIGIN_LIVE_HANDLER === $line->origin && $length < self::MAX_LIVE_HANDLER_CHAIN) {
            ++$length;
            $answering = json_decode((string) $line->details, true)['answering'] ?? null;
            $line = is_int($answering) ? History::find($answering) : null;
            if (!$line)
                break;
        }

        return $length;
    }

    private function triggerFromDevice(History $answered, EventDelivery $delivery, string $type, string $payload, ?Beacon $beacon): History
    {
        $details = ['event' => $type, 'payload' => json_decode($payload), 'device' => $delivery->hostname, 'answering' => $answered->id];
        $line = $this->history->log($answered->workspace, self::HISTORY_TYPE, $details, HistoryService::ORIGIN_DEVICE, signal: ['event' => $type, 'device' => $delivery->connection_uuid], parent: $beacon?->history);

        $this->announcer->announce($answered->workspace, $line->id, $type, $payload, $beacon?->id);

        return $line;
    }

    private function beaconOf(EventDelivery $delivery): ?Beacon
    {
        $beacon = null === $delivery->access_key ? null : AccessKey::find($delivery->access_key)?->beacon;

        return null === $beacon ? null : Beacon::find($beacon);
    }

    /**
     * The type the devices received for a line : the event itself for an `event.triggered` line.
     */
    private function eventTypeOf(History $line): string
    {
        if (self::HISTORY_TYPE !== $line->type)
            return $line->type;

        return json_decode((string) $line->details, true)['event'] ?? $line->type;
    }

    /**
     * @return Bunch<int,QuickAction> Oldest first
     */
    public function listQuickActions(int $workspace): Bunch
    {
        return QuickAction::select()
            ->where('workspace', $workspace)
            ->order('id', 'ASC')
            ->toBunch();
    }

    public function createQuickAction(int $workspace, string $name, ?string $description, string $type, string $payload): QuickAction
    {
        return (new QuickAction([
            'workspace' => $workspace,
            'name' => $name,
            'description' => '' === trim((string) $description) ? null : trim($description),
            'type' => $type,
            'payload' => $payload,
            'created_at' => new \DateTimeImmutable(),
        ]))->save();
    }

    /**
     * @param array<string,mixed> $values By parameter name of its payload
     */
    public function triggerQuickAction(int $workspace, int $user, QuickAction $action, array $values): History|PayloadRefusal
    {
        $payload = PayloadTemplate::render($action->payload, $values, TriggerEventRequest::MAX_PAYLOAD_BYTES);

        return $payload instanceof PayloadRefusal ? $payload : $this->triggerAsUser($workspace, $user, $action->type, $payload);
    }

    public function deleteQuickAction(QuickAction $action): void
    {
        QuickAction::deleteId($action->id);
    }

    public function findQuickAction(int $workspace, int $id): ?QuickAction
    {
        $action = QuickAction::find($id);

        return $action && $action->workspace === $workspace ? $action : null;
    }
}
