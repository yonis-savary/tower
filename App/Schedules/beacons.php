<?php

use App\Domain\Beacon\BeaconService;

Cube\everyMinute([BeaconService::class, 'expireDue']);
Cube\daily([BeaconService::class, 'purgeExpired']);
