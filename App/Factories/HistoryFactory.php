<?php

namespace App\Factories;

use App\Models\History;
use Cube\Data\Models\ModelFactory;
use Faker\Generator;

/**
 * @extends ModelFactory<History>
 */
class HistoryFactory extends ModelFactory
{
    public static function getModelClass(): string
    {
        return History::class;
    }

    protected function definition(Generator $faker): array
    {
        return [
            // A top-level line : the factory would otherwise build its parent line, and that one's, without end
            'parent' => null,
        ];
    }
}
