<?php

use App\Domain\LiveHandler\LiveHandlerService;
use App\Security\ApiTokenService;

Cube\daily([LiveHandlerService::class, 'purgeExpiredRuns']);
Cube\daily([ApiTokenService::class, 'purgeExpiredLiveHandlerTokens']);
