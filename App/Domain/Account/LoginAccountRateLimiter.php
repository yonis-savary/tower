<?php

namespace App\Domain\Account;

use Cube\Env\Cache;
use Cube\Security\RateLimiting\RateLimiter;

class LoginAccountRateLimiter extends RateLimiter
{
    public const MAX_FAILURES = 5;

    protected function limit(): int
    {
        return self::MAX_FAILURES;
    }

    protected function window(): int
    {
        return 15 * Cache::MINUTE;
    }
}
