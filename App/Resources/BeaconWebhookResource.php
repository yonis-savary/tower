<?php

namespace App\Resources;

use App\Domain\Webhook\WebhookService;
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
    public function __construct(
        protected WebhookService $webhooks,
    ) {}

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
            'events' => $this->webhooks->eventsOf($model),
            'last_called_at' => $model->last_called_at,
        ];
    }
}
