<?php

namespace App\Factories;

use App\Models\LiveHandler;
use Cube\Data\Models\ModelFactory;
use Faker\Generator;

/**
 * @extends ModelFactory<LiveHandler>
 */
class LiveHandlerFactory extends ModelFactory
{
    public static function getModelClass(): string
    {
        return LiveHandler::class;
    }

    protected function definition(Generator $faker): array
    {
        return [
            'language' => 'python',
            'source' => "from tower import tower\nprint(tower.message['event'])\n",
            'config' => json_encode(['repository' => 'api'], JSON_THROW_ON_ERROR),
            'listen' => json_encode(['pr.pipeline.*'], JSON_THROW_ON_ERROR),
        ];
    }
}
