<?php

namespace App\Resources;

use App\Models\Webhook;
use Cube\Data\Models\Model;
use Cube\Data\Models\ModelResource;
use Cube\Data\OpenAPI\Attributes\Nullable;

/**
 * @extends ModelResource<Webhook>
 */
#[Nullable(['last_called_at'])]
class BeaconWebhookResource extends ModelResource
{
    public static function getModelClass(): string
    {
        return Webhook::class;
    }

    /**
     * @param Webhook $model
     */
    public function toArray(Model $model): array
    {
        return [
            'id' => $model->id,
            'name' => $model->name,
            'path' => '/api/hooks/'.$model->uuid,
            'events' => $model->events,
            'last_called_at' => $model->last_called_at,
        ];
    }
}
