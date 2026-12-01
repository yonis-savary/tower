<?php

namespace App\Resources;

use App\Domain\LiveHandler\LiveHandlerService;
use App\Models\LiveHandlerVersion;
use Cube\Data\Models\Model;
use Cube\Data\Models\ModelResource;

/**
 * @extends ModelResource<LiveHandlerVersion>
 */
class LiveHandlerVersionResource extends ModelResource
{
    public function __construct(
        protected LiveHandlerService $handlers,
    ) {}

    public static function getModelClass(): string
    {
        return LiveHandlerVersion::class;
    }

    /**
     * @param LiveHandlerVersion $model
     */
    public function toArray(Model $model): array
    {
        return [
            'version' => $model->version,
            'name' => $model->name,
            'language' => $model->language,
            'listen' => $this->handlers->decodeListen($model->listen),
            'origin' => $model->origin,
            'created_at' => $model->created_at,
        ];
    }
}
