<?php

namespace App\Domain\History;

use App\Domain\Event\EventService;
use App\Domain\Workspace\WorkspaceSignals;
use App\Models\EventDelivery;
use App\Models\History;
use App\Models\WebhookCall;
use Cube\Data\Bunch;
use Cube\Data\Database\Query;

class HistoryService
{
    public const ORIGIN_USER = 'user';
    public const ORIGIN_DEVICE = 'device';
    public const ORIGIN_INTEGRATION = 'integration';
    public const ORIGIN_WEBHOOK = 'webhook';
    public const ORIGIN_SCHEDULE = 'schedule';
    public const ORIGIN_MCP = 'mcp';
    public const ORIGIN_AGENDA = 'agenda';
    public const ORIGIN_LIVE_HANDLER = 'live_handler';

    public const DELIVERY_PENDING = 'pending';
    public const DELIVERY_RUNNING = 'running';
    public const DELIVERY_RECEIVED = 'received';
    public const DELIVERY_SUCCEEDED = 'succeeded';
    public const DELIVERY_FAILED = 'failed';
    /** What a connector may answer */
    public const DELIVERY_ANSWERS = [self::DELIVERY_RUNNING, self::DELIVERY_RECEIVED, self::DELIVERY_SUCCEEDED, self::DELIVERY_FAILED];
    private const DELIVERY_FINAL = [self::DELIVERY_RECEIVED, self::DELIVERY_SUCCEEDED, self::DELIVERY_FAILED];
    private const MAX_RESPONSE_BYTES = 65535;

    private const PAGE_SIZE = 50;

    protected WorkspaceSignals $signals;

    public function __construct(?WorkspaceSignals $signals = null)
    {
        $this->signals = $signals ?? WorkspaceSignals::getInstance();
    }

    /**
     * @param string               $type What happened, translated by the frontend (`device.connected`, `key.revoked`...)
     * @param array<string,mixed> $details Values shown with the line
     * @param array<string,scalar|null> $signal  Sent with the `history.created` signal, for the browsers drawing the flow of events
     * @param ?int $parent The line this one is listed under, out of the history of the workspace
     */
    public function log(int $workspace, string $type, array $details = [], string $origin = self::ORIGIN_USER, ?int $user = null, ?int $task = null, array $signal = [], ?int $parent = null): History
    {
        // A user acting through an API token is logged with the origin and the name of that token
        $actor = HistoryActor::getInstance();
        if (self::ORIGIN_USER === $origin && null !== $actor->tokenName) {
            $origin = $actor->origin;
            $details['token'] = $actor->tokenName;
        }

        $line = (new History([
            'workspace' => $workspace,
            'type' => $type,
            'origin' => $origin,
            'user' => $user,
            'task' => $task,
            'parent' => $parent,
            'details' => $this->encode($details),
            'created_at' => new \DateTimeImmutable(),
        ]))->save();

        $this->signals->send($workspace, WorkspaceSignals::HISTORY_CREATED, ['history_type' => $type, 'history' => $line->id, 'origin' => $origin, ...(null === $parent ? [] : ['parent' => $parent]), ...$signal]);

        return $line;
    }

    /**
     * Written before the event is sent : the connector answers with the id of this delivery.
     *
     * @param string $payload JSON object
     */
    public function logDelivery(int $history, string $connectionUuid, ?string $hostname, string $payload, ?int $accessKey = null): EventDelivery
    {
        $delivery = (new EventDelivery([
            'history' => $history,
            'connection_uuid' => $connectionUuid,
            'hostname' => $hostname,
            'payload' => $payload,
            'status' => self::DELIVERY_PENDING,
            'access_key' => $accessKey,
        ]))->save();

        $this->signalDelivery($delivery);

        return $delivery;
    }

    /**
     * Stores what a connector answered for one of its deliveries. It may come after a reconnection,
     * so the delivery is matched by the access key, not by the connection.
     *
     * @return bool false when the delivery is unknown, belongs to another key, or is already finished
     */
    public function recordResponse(int $accessKey, int $delivery, string $status, ?int $exitCode = null, ?string $output = null): bool
    {
        $found = EventDelivery::find($delivery);
        if (!$found || $found->access_key !== $accessKey || in_array($found->status, self::DELIVERY_FINAL, true))
            return false;

        $found->status = $status;
        if (in_array($status, self::DELIVERY_FINAL, true)) {
            $found->exit_code = $exitCode;
            $found->response = null === $output || '' === $output ? null : mb_scrub(mb_strcut($output, 0, self::MAX_RESPONSE_BYTES, 'UTF-8'), 'UTF-8');
            $found->responded_at = new \DateTimeImmutable();
        }
        $found->save();

        $this->signalDelivery($found);

        return true;
    }

    private function signalDelivery(EventDelivery $delivery): void
    {
        if ($line = History::find($delivery->history))
            $this->signals->send($line->workspace, WorkspaceSignals::DELIVERY_UPDATED, ['history' => $delivery->history, 'device' => $delivery->connection_uuid, 'status' => $delivery->status]);
    }

    /**
     * @param ?int $parent The lines listed under this one, else the lines of the workspace
     *
     * @return Bunch<int,History>
     */
    public function page(int $workspace, ?int $before = null, ?int $parent = null): Bunch
    {
        $query = History::select()->where('workspace', $workspace);
        null === $parent ? $query->whereRaw('parent IS NULL') : $query->where('parent', $parent);
        if (null !== $before)
            $query->where('id', $before, '<');

        return $query
            ->order('id', 'DESC')
            ->limit(self::PAGE_SIZE)
            ->toBunch();
    }

    /**
     * @return Bunch<int,History> The events sent to the devices of a workspace : launched by hand, by a
     *                            quick action, a webhook or a schedule, or brought by an integration. Newest first, with their deliveries
     */
    public function recentEvents(int $workspace, int $limit): Bunch
    {
        return History::select(['eventDeliveries'])
            ->where('workspace', $workspace)
            ->whereRaw('history.parent IS NULL')
            ->whereGroup(fn ($query) => $query
                ->where('type', EventService::HISTORY_TYPE)
                ->or()->where('type', 'pr.%', 'LIKE')
                ->or()->where('type', 'jira.%', 'LIKE'))
            ->order('id', 'DESC')
            ->limit($limit)
            ->toBunch();
    }

    public function find(int $workspace, int $id): ?History
    {
        $line = History::find($id);

        return $line && $line->workspace === $workspace ? $line : null;
    }

    public function deliveriesOf(History $line): Bunch
    {
        return EventDelivery::select()
            ->where('history', $line->id)
            ->order('id', 'ASC')
            ->toBunch();
    }

    /**
     * @param ?string $type Only the children of this type
     */
    public function countChildren(int $line, ?string $type = null): int
    {
        $query = History::select()->where('parent', $line);
        if (null !== $type)
            $query->where('type', $type);

        return $query->count();
    }

    /**
     * A line goes with its parent, even when younger.
     */
    public function purgeExpired(HistoryConfiguration $configuration): void
    {
        $limit = new \DateTimeImmutable("-{$configuration->retentionDays} days");
        $expiredOrTheirChildren = $this->expiredLines($limit)
            ->or()
            ->whereIn('parent', $this->expiredLines($limit), 'history');
        EventDelivery::delete()
            ->whereIn('history', $expiredOrTheirChildren)
            ->fetch();

        $expired = $this->expiredLines($limit);
        History::delete()
            ->whereIn('parent', $expired)
            ->fetch();
        History::delete()->where('created_at', $limit, '<')->fetch();
        WebhookCall::delete()->where('created_at', $limit, '<')->fetch();
    }

    private function expiredLines(\DateTimeInterface $limit): Query
    {
        return Query::select('history')
            ->selectField('id', 'history')
            ->where('created_at', $limit, '<', 'history');
    }

    private function encode(array $details): string
    {
        // As an object : an empty array must stay {}
        return json_encode((object) $details, JSON_THROW_ON_ERROR | JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES);
    }
}
