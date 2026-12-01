<?php

namespace App\Factories;

use App\Models\Beacon;
use Cube\Data\Models\ModelFactory;
use Faker\Generator;

/**
 * A list of patterns in receive_workspace : the OpenAPI document reads the shape of a beacon from one of these.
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
            'receive_workspace' => ['test.b'],
            'emit_to_workspace' => false,
        ];
    }
}
