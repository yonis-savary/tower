<?php

namespace App\Factories;

use App\Models\Webhook;
use Cube\Data\Models\ModelFactory;
use Faker\Generator;

/**
 * @extends ModelFactory<Webhook>
 */
class WebhookFactory extends ModelFactory
{
    public static function getModelClass(): string
    {
        return Webhook::class;
    }

    protected function definition(Generator $faker): array
    {
        return [
            // The factory would otherwise create a beacon, which takes the webhook out of the workspace
            'beacon' => null,
            'events' => ['deploy.finished'],
        ];
    }
}
