<?php

namespace App\Domain\Beacon;

use App\Channels\DevicesChannel;
use App\Domain\AccessKey\AccessKeyService;
use App\Domain\Event\EventService;
use App\Domain\History\HistoryConfiguration;
use App\Domain\History\HistoryService;
use App\Domain\Webhook\WebhookService;
use App\Models\AccessKey;
use App\Models\Beacon;
use App\Models\ConfigDownload;
use App\Models\EventDelivery;
use App\Models\History;
use App\Models\Webhook;
use App\Models\WebhookCall;
use Cube\Data\Bunch;

class BeaconService
{
    public const MIN_HOURS = 1;
    public const MAX_HOURS = 168;
    public const MAX_ACTIVE = 5;
    public const MAX_WEBHOOKS = 5;

    public function __construct(
        protected HistoryService $history,
        protected WebhookService $webhooks,
        protected AccessKeyService $keys,
        protected DevicesChannel $devices,
    ) {}

    /**
     * @return Bunch<int,Beacon> Newest first
     */
    public function listFor(int $workspace): Bunch
    {
        return Beacon::select()
            ->where('workspace', $workspace)
            ->order('id', 'DESC')
            ->toBunch();
    }

    public function find(int $workspace, int $id): ?Beacon
    {
        $beacon = Beacon::find($id);

        return $beacon && $beacon->workspace === $workspace ? $beacon : null;
    }

    /**
     * Its webhooks and its configuration only serve the beacon : the configuration receives its
     * events alone, whatever it listens to.
     *
     * @param list<array{name: string, events: list<string>}> $webhooks
     *
     * @return ?CreatedBeacon null when the workspace already has as many active beacons as it may
     */
    public function create(int $workspace, int $user, string $name, int $hours, array $webhooks, ?array $receiveWorkspace = null, bool $emitToWorkspace = false): ?CreatedBeacon
    {
        if ($this->activeIn($workspace)->count() >= self::MAX_ACTIVE)
            return null;

        $expiresAt = date('Y-m-d H:i:s', strtotime("+{$hours} hours"));
        $receiveWorkspace = null === $receiveWorkspace ? null : array_values(array_unique($receiveWorkspace));
        $details = ['name' => $name, 'expires_at' => date(DATE_ATOM, strtotime($expiresAt))];
        if (null !== $receiveWorkspace)
            $details['receive_workspace'] = $receiveWorkspace;
        if ($emitToWorkspace)
            $details['emit_to_workspace'] = true;

        $line = $this->history->log($workspace, 'beacon.created', $details, user: $user);
        $beacon = (new Beacon([
            'workspace' => $workspace,
            'name' => $name,
            'history' => $line->id,
            'created_by' => $user,
            'expires_at' => $expiresAt,
            'receive_workspace' => null === $receiveWorkspace ? null : json_encode($receiveWorkspace, JSON_THROW_ON_ERROR | JSON_UNESCAPED_SLASHES),
            'emit_to_workspace' => $emitToWorkspace,
            'created_at' => date('Y-m-d H:i:s'),
        ]))->save();

        $created = [];
        foreach ($webhooks as $webhook) {
            [$found, $secret] = $this->webhooks->create($workspace, $webhook['name'], $webhook['events'], beacon: $beacon->id);
            $created[] = ['webhook' => $found, 'secret' => $secret];
        }
        [$key, $keySecret] = $this->keys->create($workspace, $user, "Beacon {$name}", beacon: $beacon->id);

        return new CreatedBeacon(Beacon::find($beacon->id), $created, $key, $keySecret);
    }

    /**
     * Revokes its configuration, which disconnects its devices ; its webhooks refuse the calls from now on.
     *
     * @param ?int $user Who expired it before its time, null when it reached it
     *
     * @return bool false when it is already expired
     */
    public function expire(Beacon $beacon, ?int $user = null): bool
    {
        if (null !== $beacon->expired_at)
            return false;

        $beacon->expired_at = date('Y-m-d H:i:s');
        $beacon->save();

        $keys = AccessKey::select()
            ->where('beacon', $beacon->id)
            ->where('revoked_at', null)
            ->fetch();
        foreach ($keys as $key) {
            $this->keys->revoke($key);
            $this->devices->disconnectKey($key->id, 'revoked');
        }

        $this->history->log($beacon->workspace, 'beacon.expired', ['name' => $beacon->name, 'manual' => null !== $user], user: $user, parent: $beacon->history);

        return true;
    }

    public function expireDue(): void
    {
        $due = Beacon::select()
            ->where('expired_at', null)
            ->where('expires_at', date('Y-m-d H:i:s'), '<=')
            ->fetch();

        foreach ($due as $beacon)
            $this->expire($beacon);
    }

    public function countEvents(Beacon $beacon): int
    {
        return $this->history->countChildren($beacon->history, EventService::HISTORY_TYPE);
    }

    /**
     * Deletes the beacons created before the retention of the history, with their lines, webhooks
     * and configuration : a beacon lasts a week at most, they are expired long before.
     */
    public function purgeExpired(HistoryConfiguration $configuration): void
    {
        $expired = Beacon::select()
            ->where('created_at', date('Y-m-d H:i:s', strtotime("-{$configuration->retentionDays} days")), '<')
            ->fetch();

        foreach ($expired as $beacon)
            $this->delete($beacon);
    }

    private function delete(Beacon $beacon): void
    {
        $keys = array_map(fn (AccessKey $key) => $key->id, AccessKey::select()->where('beacon', $beacon->id)->fetch());
        $webhooks = array_map(fn (Webhook $webhook) => $webhook->id, Webhook::select()->where('beacon', $beacon->id)->fetch());
        $lines = array_map(fn (History $line) => $line->id, History::select()->where('parent', $beacon->history)->fetch());

        if ($keys) {
            EventDelivery::delete()->whereIn('access_key', $keys)->fetch();
            ConfigDownload::delete()->whereIn('access_key', $keys)->fetch();
        }
        if ($lines) {
            EventDelivery::delete()->whereIn('history', $lines)->fetch();
            History::delete()->whereIn('id', $lines)->fetch();
        }
        History::deleteId($beacon->history);
        if ($webhooks)
            WebhookCall::delete()->whereIn('webhook', $webhooks)->fetch();
        Webhook::delete()->where('beacon', $beacon->id)->fetch();
        AccessKey::delete()->where('beacon', $beacon->id)->fetch();
        Beacon::deleteId($beacon->id);
    }

    /**
     * @return Bunch<int,Beacon>
     */
    private function activeIn(int $workspace): Bunch
    {
        return Beacon::select()
            ->where('workspace', $workspace)
            ->where('expired_at', null)
            ->where('expires_at', date('Y-m-d H:i:s'), '>')
            ->toBunch();
    }
}
