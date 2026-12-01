<?php

namespace App\Resources;

use App\Models\LiveHandlerVersion;
use Cube\Data\Models\Model;

class LiveHandlerVersionDetailResource extends LiveHandlerVersionResource
{
    /**
     * @param LiveHandlerVersion $model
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
