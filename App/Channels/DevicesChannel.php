<?php

namespace App\Channels;

use App\Domain\AccessKey\AccessKeyService;
use App\Domain\Event\EventService;
use App\Domain\History\HistoryService;
use App\Models\AccessKey;
use App\Models\Beacon;
use App\Requests\TriggerEventRequest;
use Cube\Utils\Identifier;
use Cube\Web\Http\Rules\Param;
use Cube\Web\Http\Rules\Rule;
use Cube\Web\Websocket\Channel\Channel;
use Cube\Web\Websocket\Channel\ChannelSubscriber;
use Psr\Http\Message\RequestInterface;
use Ratchet\ConnectionInterface;

/**
 * The connection of each device, authenticated by an access key given in the handshake headers.
 */
class DevicesChannel extends Channel
{
    public const HEADER_CLIENT_ID = 'X-Tower-Client-Id';
    public const HEADER_SECRET = 'X-Tower-Secret';
    public const HEADER_HOSTNAME = 'X-Tower-Hostname';
    public const HEADER_DEVICE_TYPE = 'X-Tower-Device-Type';
    public const DEVICE_TYPES = ['desktop', 'laptop', 'mobile'];
    public const MAX_HEADER_LENGTH = 150;

    /**
     * @var array<int,int> Access key of each connection, by connection id
     */
    private array $accessKeys = [];

    /**
     * @var array<int,string> Hash of the secret each connection authenticated with, by connection id
     */
    private array $secretHashes = [];

    /**
     * @var array<int,string> Why Tower is closing a connection, by connection id
     */
    private array $closeReasons = [];

    public function __construct(
        protected AccessKeyService $keys,
        protected HistoryService $history,
    ) {}

    public function getRoute(): string
    {
        return '/devices';
    }

    public function authorize(array $slugs, RequestInterface $request): ?string
    {
        return $this->authenticate($request) ? null : 'Invalid credentials';
    }

    public function subscribe(string $path, ConnectionInterface $connection, array $slugs = [])
    {
        parent::subscribe($path, $connection, $slugs);

        $key = $this->authenticate($connection->httpRequest);
        $this->accessKeys[$connection->resourceId] = $key->id;
        $this->secretHashes[$connection->resourceId] = $key->secret_hash;
        $this->keys->markUsed($key);

        $uuid = Identifier::uuid4();
        $this->getSubscriber($connection)->send(['type' => 'connection', 'uuid' => $uuid]);
        $device = $this->describe($connection->httpRequest, $key->name, $uuid);
        ConnectedDevices::getInstance()->add($connection->resourceId, $key->workspace, $device);
        $this->history->log($key->workspace, 'device.connected', $device, HistoryService::ORIGIN_DEVICE);
    }

    /**
     * @return array{uuid: string, hostname: ?string, type: string, user_agent: ?string, access_key: string, connected_at: string}
     */
    public function describe(RequestInterface $request, string $accessKey, string $uuid): array
    {
        $type = $request->getHeaderLine(self::HEADER_DEVICE_TYPE);

        return [
            'uuid' => $uuid,
            'hostname' => $this->cleanHeader($request->getHeaderLine(self::HEADER_HOSTNAME)),
            'type' => in_array($type, self::DEVICE_TYPES, true) ? $type : 'unknown',
            'user_agent' => $this->cleanHeader($request->getHeaderLine('User-Agent')),
            'access_key' => $accessKey,
            'connected_at' => date(DATE_ATOM),
        ];
    }

    // Written by the client : invalid UTF-8 would make the JSON sent to the browsers fail
    private function cleanHeader(string $value): ?string
    {
        $clean = trim(mb_substr(preg_replace('/\p{C}/u', '', mb_scrub($value, 'UTF-8')), 0, self::MAX_HEADER_LENGTH));

        return '' === $clean ? null : $clean;
    }

    public function unsubscribe(ConnectionInterface $connection): bool
    {
        $id = $connection->resourceId;
        $reason = $this->closeReasons[$id] ?? 'connection_closed';
        unset($this->accessKeys[$id], $this->secretHashes[$id], $this->closeReasons[$id]);

        if ($removed = ConnectedDevices::getInstance()->remove($id)) {
            $this->history->log($removed['workspace'], 'device.disconnected', [
                'uuid' => $removed['device']['uuid'],
                'hostname' => $removed['device']['hostname'],
                'access_key' => $removed['device']['access_key'],
                'reason' => $reason,
            ], HistoryService::ORIGIN_DEVICE);
        }

        return parent::unsubscribe($connection);
    }

    public function dispatch(string $path, array $data = [])
    {
        if ('event' === ($data['type'] ?? null)) {
            $this->deliverEvent($data);
            return;
        }

        if ('disconnect' !== ($data['type'] ?? null)) {
            parent::dispatch($path, $data);
            return;
        }

        $connections = isset($data['uuid'])
            ? ConnectedDevices::getInstance()->connectionsOf($data['workspace'], $data['uuid'])
            : array_keys($this->accessKeys, $data['access_key'], true);

        foreach ($connections as $connectionId) {
            if (!$subscriber = $this->subscribers[$connectionId] ?? null)
                continue;

            $this->closeReasons[$connectionId] = $data['reason'];
            $subscriber->send(['type' => 'disconnect', 'reason' => $data['reason']]);
            $subscriber->connection->close();
        }
    }

    /**
     * Send an event to every device connected to this workspace.
     *
     * @param int    $id      Its line in the history
     * @param string $payload JSON object
     */
    public function sendEvent(int $workspace, int $id, string $event, string $payload, ?int $beacon = null): void
    {
        $this->emit(['type' => 'event', 'workspace' => $workspace, 'id' => $id, 'event' => $event, 'payload' => $payload, 'beacon' => $beacon]);
    }

    /**
     * Only to the devices whose configuration listens to this event, and belongs to the same beacon
     * as the event, or to none. A beacon opened to the workspace widens that : one that emits sends its
     * events to the workspace too, one that receives gets the workspace events matching its patterns.
     * The listened patterns are read at each event : a change made in the front applies without reconnecting.
     */
    private function deliverEvent(array $data): void
    {
        $connected = ConnectedDevices::getInstance();
        $connections = array_filter($connected->connectionsIn($data['workspace']), fn (int $id) => isset($this->subscribers[$id], $this->accessKeys[$id]));
        if (!$connections)
            return;

        $keys = AccessKey::select()
            ->whereIn('id', array_unique(array_map(fn (int $id) => $this->accessKeys[$id], $connections)))
            ->fetch();
        $keysById = [];
        $listen = [];
        foreach ($keys as $key) {
            $keysById[$key->id] = $key;
            $listen[$key->id] = $this->keys->listenOf($key);
        }

        $eventBeacon = $data['beacon'] ?? null;
        $beaconIds = array_filter([$eventBeacon, ...array_map(fn (AccessKey $key) => $key->beacon, $keys)], fn (?int $id) => null !== $id);
        $beacons = [];
        foreach (Beacon::select()->whereIn('id', array_values(array_unique($beaconIds)))->fetch() as $beacon)
            $beacons[$beacon->id] = $beacon;
        $workspaceEvent = null === $eventBeacon || (bool) (($beacons[$eventBeacon] ?? null)?->emit_to_workspace);

        foreach ($connections as $connectionId) {
            $key = $this->accessKeys[$connectionId];
            if (!isset($keysById[$key]) || !$this->isStillValid($keysById[$key], $connectionId))
                continue;
            if (!$this->reaches($keysById[$key], $listen[$key], $data['event'], $eventBeacon, $workspaceEvent, $beacons))
                continue;

            $device = $connected->deviceOf($connectionId);
            $delivery = $this->history->logDelivery($data['id'], $device['uuid'], $device['hostname'], $data['payload'], $key);

            $this->subscribers[$connectionId]->send([
                'type' => 'event',
                'id' => $data['id'],
                'delivery' => $delivery->id,
                'workspace' => $data['workspace'],
                'event' => $data['event'],
                'payload' => json_decode($data['payload']),
            ]);
        }
    }

    /**
     * @param list<string>       $listen
     * @param array<int,Beacon> $beacons
     */
    private function reaches(AccessKey $key, array $listen, string $event, ?int $eventBeacon, bool $workspaceEvent, array $beacons): bool
    {
        if ($key->beacon === $eventBeacon)
            return $this->keys->listens($listen, $event);
        if (!$workspaceEvent)
            return false;
        if (null === $key->beacon)
            return $this->keys->listens($listen, $event);

        return $this->keys->listens(($beacons[$key->beacon] ?? null)?->receivedWorkspacePatterns() ?? [], $event);
    }

    public function getMessageRule(): ?Rule
    {
        return Param::object([
            'type' => Param::string()->inArray(['response']),
            'delivery' => Param::integer(),
            'status' => Param::string()->inArray(HistoryService::DELIVERY_ANSWERS),
            'exit_code' => Param::integer(nullable: true)->optional(),
            'output' => Param::string(trim: false, nullable: true)->optional(),
            'next' => Param::array(Param::object([
                'type' => TriggerEventRequest::typeRule(),
                'payload' => TriggerEventRequest::objectPayloadRule()->optional(),
            ]))->withValueCondition(
                fn ($next) => is_array($next) && count($next) <= EventService::MAX_NEXT_EVENTS,
                '{key} lists '.EventService::MAX_NEXT_EVENTS.' events at most'
            )->optional(),
        ]);
    }

    /**
     * What a connector answers for a delivery : `running` when its handler starts, then the result.
     */
    public function onMessage(ChannelSubscriber $from, array $data): void
    {
        $key = $this->accessKeys[$from->connection->resourceId] ?? null;
        $accessKey = null === $key ? null : AccessKey::find($key);
        if (!$accessKey || !$this->isStillValid($accessKey, $from->connection->resourceId))
            return;

        if (!$this->history->recordResponse($key, $data['delivery'], $data['status'], $data['exit_code'] ?? null, $data['output'] ?? null) || empty($data['next']))
            return;

        // Built here rather than injected : it announces through this channel, which would build it again
        inject(EventService::class)->triggerNext($data['delivery'], $data['next']);
    }

    /**
     * Close the connection of this device, if it belongs to this workspace.
     */
    public function disconnectDevice(int $workspace, string $uuid, string $reason): void
    {
        $this->emit(['type' => 'disconnect', 'workspace' => $workspace, 'uuid' => $uuid, 'reason' => $reason]);
    }

    /**
     * Close every connection opened with this access key.
     */
    public function disconnectKey(int $accessKey, string $reason): void
    {
        $this->emit(['type' => 'disconnect', 'access_key' => $accessKey, 'reason' => $reason]);
    }

    // Revoking or rotating a key closes its connections through a broadcast, which may not arrive, and disabling its creator through nothing
    private function isStillValid(AccessKey $key, int $connectionId): bool
    {
        return null === $key->revoked_at
            && $key->secret_hash === ($this->secretHashes[$connectionId] ?? null)
            && $this->keys->creatorAllows($key);
    }

    private function authenticate(RequestInterface $request): ?AccessKey
    {
        return $this->keys->authenticate(
            $request->getHeaderLine(self::HEADER_CLIENT_ID),
            $request->getHeaderLine(self::HEADER_SECRET),
        );
    }
}
