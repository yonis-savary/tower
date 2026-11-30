<?php

namespace App\Domain\Webhook;

use App\Models\Webhook;
use Cube\Env\Cache;

class WebhookThrottle
{
    public const WINDOW_SECONDS = Cache::MINUTE;
    public const MAX_CALLS = 60;

    /**
     * Counts the call when it is let through.
     */
    public function allows(Webhook $webhook, ?Cache $cache = null): bool
    {
        $cache ??= Cache::getInstance()->child('webhook-throttle');

        $key = 'webhook-'.$webhook->uuid;
        $since = time() - self::WINDOW_SECONDS;
        $calls = array_values(array_filter($cache->get($key, []), fn (int $at) => $at > $since));
        if (count($calls) >= self::MAX_CALLS)
            return false;

        $cache->set($key, [...$calls, time()], self::WINDOW_SECONDS);

        return true;
    }
}
