<?php

namespace App\Resources;

use App\Models\LiveHandlerRun;
use Cube\Data\Models\Model;
use Cube\Data\OpenAPI\Attributes\Nullable;

#[Nullable(['history', 'exit_code', 'duration_ms'])]
class LiveHandlerRunDetailResource extends LiveHandlerRunResource
{
    /**
     * @param LiveHandlerRun $model
     */
    public function toArray(Model $model): array
    {
        $next = json_decode((string) $model->next, true);

        return [
            ...parent::toArray($model),
            'output' => (string) $model->output,
            'errors' => (string) $model->errors,
            'next' => is_array($next) ? $next : [],
        ];
    }
}
