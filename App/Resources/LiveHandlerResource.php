<?php

namespace App\Resources;

use App\Domain\LiveHandler\LiveHandlerService;
use App\Models\LiveHandler;
use App\Models\LiveHandlerRun;
use Cube\Data\Models\Model;
use Cube\Data\Models\ModelResource;
use Cube\Data\OpenAPI\Attributes\Nullable;

/**
 * @extends ModelResource<LiveHandler>
 */
#[Nullable(['last_run'])]
class LiveHandlerResource extends ModelResource
{
    public function __construct(
        protected LiveHandlerService $handlers,
    ) {}

    public static function getModelClass(): string
    {
        return LiveHandler::class;
    }

    /**
     * @param LiveHandler $model
     */
    public function toArray(Model $model): array
    {
        $lastRun = LiveHandlerRun::select()
            ->where('live_handler', $model->id)
            ->order('id', 'DESC')
            ->first();

        return [
            'id' => $model->id,
            'name' => $model->name,
            'language' => $model->language,
            'listen' => $this->handlers->decodeListen($model->listen),
            'enabled' => (bool) $model->enabled,
            'position' => $model->position,
            'version' => $model->version,
            'updated_at' => $model->updated_at,
            'last_run' => $lastRun ? ['id' => $lastRun->id, 'status' => $lastRun->status, 'created_at' => $lastRun->created_at] : null,
        ];
    }
}
