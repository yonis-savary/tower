<?php

namespace App\Domain\AgentKit;

class AgentKitFile
{
    public const KIND_GUIDELINES = 'guidelines';
    public const KIND_SKILL = 'skill';

    public function __construct(
        public readonly string $name,
        public readonly string $kind,
        public readonly string $path,
        public readonly string $description,
        public readonly string $content,
    ) {}
}
