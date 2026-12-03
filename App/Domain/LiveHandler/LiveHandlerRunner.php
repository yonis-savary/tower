<?php

namespace App\Domain\LiveHandler;

use App\Domain\Event\EventService;
use App\Domain\Workspace\WorkspaceService;
use App\Domain\Workspace\WorkspaceSignals;
use App\Models\History;
use App\Models\LiveHandler;
use App\Models\LiveHandlerRun;
use App\Models\User;
use App\Sandbox\SandboxBusy;
use App\Sandbox\SandboxClient;
use App\Sandbox\SandboxConfiguration;
use App\Sandbox\SandboxRun;
use App\Security\ApiTokenService;
use Cube\Env\Logger\Logger;

class LiveHandlerRunner
{
    private const MAX_STORED_BYTES = 65535;
    private const TOKEN_MARGIN_SECONDS = 30;

    public function __construct(
        protected LiveHandlerService $handlers,
        protected SandboxClient $sandbox,
        protected SandboxConfiguration $configuration,
        protected ApiTokenService $tokens,
        protected EventService $events,
        protected WorkspaceService $workspaces,
    ) {}

    /**
     * Delivered again after a busy sandbox : the handlers that already ran for the event are skipped.
     *
     * @param string $payload JSON object
     *
     * @throws SandboxBusy
     */
    public function deliver(int $workspace, int $history, string $event, string $payload, bool $giveUpWhenBusy): void
    {
        $line = History::find($history);
        foreach ($this->handlers->listeningHandlers($workspace, $event) as $handler) {
            if (!$this->ownerCanRun($handler) || $this->handlers->hasRunFor($handler, $history))
                continue;

            $run = $this->run($handler, $event, json_decode($payload, true) ?? [], $line, manual: false, giveUpWhenBusy: $giveUpWhenBusy);
            if ($run->status === SandboxRun::SUCCEEDED && $line)
                $this->events->triggerFromLiveHandler($handler, $line, json_decode((string) $run->next, true) ?? []);
        }
    }

    /**
     * @param array<string,mixed> $payload
     *
     * @throws SandboxBusy
     */
    public function runManually(LiveHandler $handler, string $event, array $payload): LiveHandlerRun
    {
        return $this->run($handler, $event, $payload, null, manual: true, giveUpWhenBusy: false);
    }

    /**
     * @param array<string,mixed> $payload
     */
    private function run(LiveHandler $handler, string $event, array $payload, ?History $line, bool $manual, bool $giveUpWhenBusy): LiveHandlerRun
    {
        $message = [
            'id' => $line?->id,
            'event' => $event,
            'payload' => (object) $payload,
            'workspace' => $handler->workspace,
            'config' => (object) $this->handlers->decodeConfig($handler->config),
            'handler' => ['id' => $handler->id, 'name' => $handler->name, 'version' => $handler->version],
            'manual' => $manual,
        ];
        $pair = "u{$handler->user}-w{$handler->workspace}";
        $expiresAt = new \DateTimeImmutable('+'.($this->configuration->timeoutSeconds + self::TOKEN_MARGIN_SECONDS).' seconds');

        [$token, $value] = $this->tokens->createForLiveHandler($handler, $expiresAt);
        try {
            $result = $this->runInSandbox($pair, $handler, $message, $value, $giveUpWhenBusy);
        } finally {
            $this->tokens->revoke($token);
        }

        $run = (new LiveHandlerRun([
            'live_handler' => $handler->id,
            'version' => $handler->version,
            'history' => $line?->id,
            'event' => $event,
            'manual' => $manual,
            'status' => $result->status,
            'exit_code' => $result->exitCode,
            'output' => mb_strcut($result->output, 0, self::MAX_STORED_BYTES),
            'errors' => mb_strcut($result->errors, 0, self::MAX_STORED_BYTES),
            'next' => $result->next ? json_encode($result->next, JSON_THROW_ON_ERROR | JSON_UNESCAPED_SLASHES | JSON_UNESCAPED_UNICODE) : null,
            'duration_ms' => $result->durationMs,
            'created_at' => new \DateTimeImmutable(),
        ]))->save();

        WorkspaceSignals::getInstance()->send($handler->workspace, WorkspaceSignals::LIVE_HANDLER_RAN, ['handler' => $handler->id, 'run' => $run->id, 'status' => $run->status]);

        return $run;
    }

    private function ownerCanRun(LiveHandler $handler): bool
    {
        $owner = User::find($handler->user);

        return $owner && !$owner->disabled_at && $this->workspaces->isMember($owner->id, $handler->workspace);
    }

    private function runInSandbox(string $pair, LiveHandler $handler, array $message, string $token, bool $giveUpWhenBusy): SandboxRun
    {
        try {
            return $this->sandbox->run($pair, $handler->language, $handler->source, $message, $token);
        } catch (SandboxBusy $busy) {
            if (!$giveUpWhenBusy)
                throw $busy;
            Logger::getInstance()->warning('Live handler {handler} not run, the sandbox stayed busy : {reason}', ['handler' => $handler->id, 'reason' => $busy->getMessage()]);

            return SandboxRun::unavailable($busy->getMessage());
        }
    }
}
