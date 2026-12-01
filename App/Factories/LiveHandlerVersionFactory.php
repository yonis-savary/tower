<?php

namespace App\Factories;

use App\Models\LiveHandlerVersion;
use Cube\Data\Models\ModelFactory;
use Faker\Generator;

/**
 * @extends ModelFactory<LiveHandlerVersion>
 */
class LiveHandlerVersionFactory extends ModelFactory
{
    public static function getModelClass(): string
    {
        return LiveHandlerVersion::class;
    }

    protected function definition(Generator $faker): array
    {
        return [
            'language' => 'json',
            'source' => '{"deploy.*": "echo {payload.branch}"}',
            'config' => '{}',
            'listen' => json_encode(['deploy.*'], JSON_THROW_ON_ERROR),
            'origin' => 'user',
        ];
    }
}
