<?php

namespace App\Factories;

use App\Models\AccessKey;
use Cube\Data\Models\ModelFactory;
use Faker\Generator;

/**
 * @extends ModelFactory<AccessKey>
 */
class AccessKeyFactory extends ModelFactory
{
    public static function getModelClass(): string
    {
        return AccessKey::class;
    }

    protected function definition(Generator $faker): array
    {
        return [
            // The factory would otherwise create a beacon, which takes the configuration out of the workspace
            'beacon' => null,
            'listen' => ['*'],
        ];
    }
}
