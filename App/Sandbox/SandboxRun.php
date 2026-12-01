<?php

namespace App\Sandbox;

class SandboxRun
{
    public const SUCCEEDED = 'succeeded';
    public const FAILED = 'failed';
    public const TIMEOUT = 'timeout';
    public const KILLED = 'killed';
    public const UNAVAILABLE = 'unavailable';
    public const STATUSES = [self::SUCCEEDED, self::FAILED, self::TIMEOUT, self::KILLED, self::UNAVAILABLE];

    /**
     * @param list<array{type: string, payload?: array<string,mixed>}> $next
     */
    public function __construct(
        public readonly string $status,
        public readonly ?int $exitCode,
        public readonly string $output,
        public readonly string $errors,
        public readonly ?int $durationMs,
        public readonly array $next = [],
    ) {}

    public static function unavailable(string $reason): self
    {
        return new self(self::UNAVAILABLE, null, '', $reason, null);
    }

    public static function fromAnswer(array $answer): self
    {
        $status = in_array($answer['status'] ?? null, self::STATUSES, true) ? $answer['status'] : self::FAILED;
        $next = is_array($answer['next'] ?? null) ? array_values($answer['next']) : [];

        return new self($status, $answer['exit_code'] ?? null, (string) ($answer['stdout'] ?? ''), (string) ($answer['stderr'] ?? ''), $answer['duration_ms'] ?? null, $next);
    }

    public function succeeded(): bool
    {
        return self::SUCCEEDED === $this->status;
    }
}
