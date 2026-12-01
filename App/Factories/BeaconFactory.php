<?php

namespace App\Factories;

use App\Models\Beacon;
use Cube\Data\Models\ModelFactory;
use Faker\Generator;

/**
 * Valid JSON in receive_workspace : the OpenAPI document reads the shape of a beacon from one of these.
 *
 * @extends ModelFactory<Beacon>
 */
class BeaconFactory extends ModelFactory
{
    public static function getModelClass(): string
    {
        return Beacon::class;
    }

    protected function definition(Generator $faker): array
    {
        return [
            'receive_workspace' => json_encode(['test.b'], JSON_THROW_ON_ERROR),
            'emit_to_workspace' => false,
        ];
    }
}
