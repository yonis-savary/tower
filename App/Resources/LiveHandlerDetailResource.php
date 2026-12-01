<?php

namespace App\Resources;

use App\Models\LiveHandler;
use Cube\Data\Models\Model;
use Cube\Data\OpenAPI\Attributes\Nullable;

#[Nullable(['last_run'])]
class LiveHandlerDetailResource extends LiveHandlerResource
{
    /**
     * @param LiveHandler $model
     */
    public function toArray(Model $model): array
    {
        return [
            ...parent::toArray($model),
            'source' => $model->source,
            'config' => (object) $this->handlers->decodeConfig($model->config),
        ];
    }
}
