<?php

namespace App\Domain\Webhook;

use Cube\Env\Cache;
use Cube\Security\RateLimiting\RateLimiter;

class WebhookRateLimiter extends RateLimiter
{
    public const MAX_CALLS = 60;

    protected function limit(): int
    {
        return self::MAX_CALLS;
    }

    protected function window(): int
    {
        return Cache::MINUTE;
    }
}
