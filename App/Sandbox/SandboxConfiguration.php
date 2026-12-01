<?php

namespace App\Sandbox;

use Cube\Env\Configuration\ConfigurationElement;

class SandboxConfiguration extends ConfigurationElement
{
    public function __construct(
        public readonly ?string $token = null,
        public readonly string $socketPath = '/run/sandbox/sandbox.sock',
        public readonly int $timeoutSeconds = 60,
    ) {}

    public function isEnabled(): bool
    {
        return '' !== (string) $this->token;
    }
}
