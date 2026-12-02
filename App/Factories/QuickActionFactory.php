<?php

namespace App\Factories;

use App\Models\QuickAction;
use Cube\Data\Models\ModelFactory;
use Faker\Generator;

/**
 * A payload with parameters : the OpenAPI document reads the shape of a quick action from one of these.
 *
 * @extends ModelFactory<QuickAction>
 */
class QuickActionFactory extends ModelFactory
{
    public static function getModelClass(): string
    {
        return QuickAction::class;
    }

    protected function definition(Generator $faker): array
    {
        return [
            'name' => 'Deploy',
            'type' => 'deploy.start',
            'payload' => '{"env": "{{env=prod}}", "ticket": {{ticket}}}',
        ];
    }
}
