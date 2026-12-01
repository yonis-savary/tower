<?php

namespace App\Domain\Release;

use Cube\Env\Storage;

class DegradedMode
{
    // Written by Docker/release.sh when it brings the previous release back, removed by the next make deploy
    public const FILE = 'release-degraded.json';

    /**
     * @return ?array{since: string, failing: string}
     */
    public function current(?Storage $storage = null): ?array
    {
        $storage ??= Storage::getInstance();
        if (!$storage->isFile(self::FILE))
            return null;

        $state = json_decode($storage->read(self::FILE), true);

        return ['since' => (string) ($state['since'] ?? ''), 'failing' => (string) ($state['failing'] ?? '')];
    }
}
