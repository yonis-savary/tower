<?php

namespace App\Factories;

use App\Domain\Workspace\WorkspaceService;
use App\Models\Workspace;
use Cube\Data\Models\ModelFactory;
use Faker\Generator;

/**
 * @extends ModelFactory<Workspace>
 */
class WorkspaceFactory extends ModelFactory
{
    public static function getModelClass(): string
    {
        return Workspace::class;
    }

    protected function definition(Generator $faker): array
    {
        return [
            'sections' => $faker->randomElements(WorkspaceService::SECTIONS, null),
            'accent_color' => $faker->hexColor(),
        ];
    }
}
