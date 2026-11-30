<?php

namespace App\Domain\Beacon;

use App\Models\AccessKey;
use App\Models\Beacon;
use App\Models\Webhook;

class CreatedBeacon
{
    /**
     * @param list<array{webhook: Webhook, secret: string}> $webhooks
     */
    public function __construct(
        public readonly Beacon $beacon,
        public readonly array $webhooks,
        public readonly AccessKey $key,
        #[\SensitiveParameter] public readonly string $keySecret,
    ) {}
}
