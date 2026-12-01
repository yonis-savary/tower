<?php

namespace App\Factories;

use App\Models\LiveHandlerRun;
use Cube\Data\Models\ModelFactory;
use Faker\Generator;

/**
 * @extends ModelFactory<LiveHandlerRun>
 */
class LiveHandlerRunFactory extends ModelFactory
{
    public static function getModelClass(): string
    {
        return LiveHandlerRun::class;
    }

    protected function definition(Generator $faker): array
    {
        return [
            'event' => 'pr.pipeline.failed',
            'status' => 'succeeded',
            'output' => 'Pipeline relaunched',
            'errors' => '',
            'next' => json_encode([['type' => 'pr.pipeline.relaunched', 'payload' => ['id' => 42]]], JSON_THROW_ON_ERROR),
        ];
    }
}
