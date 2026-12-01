<?php

namespace App\Domain\LiveHandler;

use App\Domain\AccessKey\AccessKeyService;
use App\Domain\History\HistoryActor;
use App\Domain\History\HistoryConfiguration;
use App\Domain\History\HistoryService;
use App\Models\ApiToken;
use App\Models\LiveHandler;
use App\Models\LiveHandlerRun;
use App\Models\LiveHandlerVersion;
use App\Queues\LiveHandlerQueue;
use App\Sandbox\SandboxConfiguration;
use Cube\Data\Bunch;

class LiveHandlerService
{
    public const LANGUAGE_JSON = 'json';
    public const LANGUAGE_PYTHON = 'python';
    public const LANGUAGES = [self::LANGUAGE_JSON, self::LANGUAGE_PYTHON];
    public const MAX_SOURCE_BYTES = 65536;
    public const MAX_CONFIG_BYTES = 16384;
    public const MAX_HANDLERS = 50;
    public const KEPT_VERSIONS = 50;
    public const RUN_PAGE_SIZE = 50;

    public function __construct(
        protected AccessKeyService $keys,
        protected HistoryService $history,
        protected SandboxConfiguration $sandbox,
    ) {}

    /**
     * @return Bunch<int,LiveHandler>
     */
    public function handlersOf(int $workspace, int $user): Bunch
    {
        return LiveHandler::select()
            ->where('workspace', $workspace)
            ->where('user', $user)
            ->order('position', 'ASC')
            ->order('id', 'ASC')
            ->toBunch();
    }

    public function find(int $workspace, int $user, int $id): ?LiveHandler
    {
        return LiveHandler::findWhere(['id' => $id, 'workspace' => $workspace, 'user' => $user]);
    }

    public function countOf(int $workspace, int $user): int
    {
        return LiveHandler::select()
            ->where('workspace', $workspace)
            ->where('user', $user)
            ->count();
    }

    public function create(int $workspace, int $user, LiveHandlerContent $content, bool $enabled): LiveHandler
    {
        $now = date('Y-m-d H:i:s');
        $handler = new LiveHandler([
            'workspace' => $workspace,
            'user' => $user,
            'position' => $this->countOf($workspace, $user),
            'enabled' => $enabled,
            'version' => 1,
            'created_at' => $now,
        ]);

        $handler = $this->fill($handler, $content)->save();
        $this->saveVersion($handler);
        $this->history->log($workspace, 'live_handler.created', ['name' => $handler->name, 'language' => $handler->language], user: $user);

        return $handler;
    }

    public function update(LiveHandler $handler, LiveHandlerContent $content, ?bool $enabled): LiveHandler
    {
        $changed = !$content->equals($this->contentOf($handler));
        if ($changed) {
            $this->fill($handler, $content);
            ++$handler->version;
        }

        $toggled = null !== $enabled && $enabled !== (bool) $handler->enabled;
        if ($toggled)
            $handler->enabled = $enabled;

        if (!$changed && !$toggled)
            return $handler;

        $handler->save();
        if ($changed) {
            $this->saveVersion($handler);
            $this->history->log($handler->workspace, 'live_handler.updated', ['name' => $handler->name, 'version' => $handler->version], user: $handler->user);
        }
        if ($toggled)
            $this->history->log($handler->workspace, $enabled ? 'live_handler.enabled' : 'live_handler.disabled', ['name' => $handler->name], user: $handler->user);

        return $handler;
    }

    public function restore(LiveHandler $handler, LiveHandlerVersion $version): LiveHandler
    {
        $restored = $this->update($handler, $this->contentOfVersion($version), null);
        $this->history->log($handler->workspace, 'live_handler.restored', ['name' => $handler->name, 'from' => $version->version, 'version' => $restored->version], user: $handler->user);

        return $restored;
    }

    /**
     * @param list<int> $order
     */
    public function reorder(int $workspace, int $user, array $order): bool
    {
        $handlers = $this->handlersOf($workspace, $user)->toArray();
        $ids = array_map(fn (LiveHandler $handler) => $handler->id, $handlers);
        if (count($order) !== count($ids) || [] !== array_diff($ids, $order))
            return false;

        $positions = array_flip(array_values($order));
        foreach ($handlers as $handler) {
            $handler->position = $positions[$handler->id];
            $handler->save();
        }

        return true;
    }

    public function delete(LiveHandler $handler): void
    {
        $this->deleteRows($handler->id);
        $this->compactPositions($handler->workspace, $handler->user);
        $this->history->log($handler->workspace, 'live_handler.deleted', ['name' => $handler->name], user: $handler->user);
    }

    public function deleteAllOf(int $workspace, ?int $user = null): void
    {
        $query = LiveHandler::select()->where('workspace', $workspace);
        if (null !== $user)
            $query->where('user', $user);

        foreach ($query->fetch() as $handler)
            $this->deleteRows($handler->id);
    }

    public function contentOf(LiveHandler $handler): LiveHandlerContent
    {
        return new LiveHandlerContent($handler->name, $handler->language, $handler->source, $this->decodeConfig($handler->config), $this->decodeListen($handler->listen));
    }

    public function contentOfVersion(LiveHandlerVersion $version): LiveHandlerContent
    {
        return new LiveHandlerContent($version->name, $version->language, $version->source, $this->decodeConfig($version->config), $this->decodeListen($version->listen));
    }

    /**
     * @return Bunch<int,LiveHandlerVersion>
     */
    public function versionsOf(LiveHandler $handler): Bunch
    {
        return LiveHandlerVersion::select()
            ->where('live_handler', $handler->id)
            ->order('version', 'DESC')
            ->toBunch();
    }

    public function findVersion(LiveHandler $handler, int $version): ?LiveHandlerVersion
    {
        return LiveHandlerVersion::findWhere(['live_handler' => $handler->id, 'version' => $version]);
    }

    /**
     * @return Bunch<int,LiveHandlerRun>
     */
    public function runsOf(LiveHandler $handler, ?int $before, ?string $status): Bunch
    {
        $query = LiveHandlerRun::select()
            ->where('live_handler', $handler->id)
            ->order('id', 'DESC')
            ->limit(self::RUN_PAGE_SIZE);
        if (null !== $before)
            $query->where('id', $before, '<');
        if (null !== $status)
            $query->where('status', $status);

        return $query->toBunch();
    }

    public function hasRunFor(LiveHandler $handler, int $history): bool
    {
        return LiveHandlerRun::existsWhere(['live_handler' => $handler->id, 'history' => $history]);
    }

    public function findRun(LiveHandler $handler, int $run): ?LiveHandlerRun
    {
        return LiveHandlerRun::findWhere(['id' => $run, 'live_handler' => $handler->id]);
    }

    /**
     * @param string $payload JSON object
     */
    public function enqueue(int $workspace, int $history, string $event, string $payload): void
    {
        if (!$this->sandbox->isEnabled() || $this->listeningHandlers($workspace, $event)->count() === 0)
            return;

        LiveHandlerQueue::queue($workspace, $history, $event, $payload);
    }

    /**
     * @return Bunch<int,LiveHandler>
     */
    public function listeningHandlers(int $workspace, string $event): Bunch
    {
        $enabledHandlers = LiveHandler::select()
            ->where('workspace', $workspace)
            ->where('enabled', true)
            ->order('user', 'ASC')
            ->order('position', 'ASC')
            ->order('id', 'ASC')
            ->toBunch();

        return $enabledHandlers->filter(fn (LiveHandler $handler) => $this->keys->listens($this->decodeListen($handler->listen), $event));
    }

    /**
     * @return array<string,mixed>
     */
    public function decodeConfig(?string $config): array
    {
        $decoded = json_decode((string) $config, true);

        return is_array($decoded) ? $decoded : [];
    }

    /**
     * @return list<string>
     */
    public function decodeListen(?string $listen): array
    {
        $decoded = json_decode((string) $listen, true);

        return is_array($decoded) ? array_values(array_filter($decoded, 'is_string')) : [];
    }

    public function purgeExpiredRuns(HistoryConfiguration $configuration): void
    {
        $limit = date('Y-m-d H:i:s', strtotime("-{$configuration->retentionDays} days"));
        LiveHandlerRun::delete()->where('created_at', $limit, '<')->fetch();
    }

    private function fill(LiveHandler $handler, LiveHandlerContent $content): LiveHandler
    {
        $handler->name = $content->name;
        $handler->language = $content->language;
        $handler->source = $content->source;
        $handler->config = $this->encode((object) $content->config);
        $handler->listen = $this->encode(array_values(array_unique($content->listen)));
        $handler->updated_at = date('Y-m-d H:i:s');

        return $handler;
    }

    private function saveVersion(LiveHandler $handler): void
    {
        (new LiveHandlerVersion([
            'live_handler' => $handler->id,
            'version' => $handler->version,
            'name' => $handler->name,
            'language' => $handler->language,
            'source' => $handler->source,
            'config' => $handler->config,
            'listen' => $handler->listen,
            'user' => $handler->user,
            'origin' => HistoryActor::getInstance()->tokenName ? HistoryService::ORIGIN_MCP : HistoryService::ORIGIN_USER,
            'created_at' => date('Y-m-d H:i:s'),
        ]))->save();

        LiveHandlerVersion::delete()
            ->where('live_handler', $handler->id)
            ->where('version', $handler->version - self::KEPT_VERSIONS, '<=')
            ->fetch();
    }

    private function deleteRows(int $handler): void
    {
        LiveHandlerRun::delete()->where('live_handler', $handler)->fetch();
        LiveHandlerVersion::delete()->where('live_handler', $handler)->fetch();
        ApiToken::delete()->where('live_handler', $handler)->fetch();
        LiveHandler::delete()->where('id', $handler)->fetch();
    }

    private function compactPositions(int $workspace, int $user): void
    {
        foreach ($this->handlersOf($workspace, $user)->toArray() as $position => $handler) {
            if ($handler->position === $position)
                continue;
            $handler->position = $position;
            $handler->save();
        }
    }

    private function encode(mixed $value): string
    {
        return json_encode($value, JSON_THROW_ON_ERROR | JSON_UNESCAPED_SLASHES | JSON_UNESCAPED_UNICODE);
    }
}
