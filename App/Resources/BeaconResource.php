<?php

namespace App\Resources;

use App\Domain\Beacon\BeaconService;
use App\Models\Beacon;
use Cube\Data\Models\Model;
use Cube\Data\Models\ModelResource;
use Cube\Data\OpenAPI\Attributes\Nullable;

/**
 * @extends ModelResource<Beacon>
 */
#[Nullable(['expired_at', 'receive_workspace', 'webhooks.*.last_called_at'])]
class BeaconResource extends ModelResource
{
    public function __construct(
        protected BeaconService $beacons,
    ) {}

    public static function getModelClass(): string
    {
        return Beacon::class;
    }

    /**
     * @param Beacon $model
     */
    public function toArray(Model $model): array
    {
        return [
            'id' => $model->id,
            'name' => $model->name,
            'active' => !$model->isExpired(),
            'history' => $model->history,
            'events' => $this->beacons->countEvents($model),
            'webhooks' => BeaconWebhookResource::of($model->loadMissing('webhooks')->webhooks),
            'receive_workspace' => null === $model->receive_workspace ? null : $model->receivedWorkspacePatterns(),
            'emit_to_workspace' => (bool) $model->emit_to_workspace,
            'created_at' => $model->created_at,
            'expires_at' => $model->expires_at,
            'expired_at' => $model->expired_at,
        ];
    }
}
