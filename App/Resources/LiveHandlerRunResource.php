<?php

namespace App\Resources;

use App\Models\LiveHandlerRun;
use Cube\Data\Models\Model;
use Cube\Data\Models\ModelResource;
use Cube\Data\OpenAPI\Attributes\Nullable;

/**
 * @extends ModelResource<LiveHandlerRun>
 */
#[Nullable(['history', 'exit_code', 'duration_ms'])]
class LiveHandlerRunResource extends ModelResource
{
    private const PREVIEW_LENGTH = 300;

    public static function getModelClass(): string
    {
        return LiveHandlerRun::class;
    }

    /**
     * @param LiveHandlerRun $model
     */
    public function toArray(Model $model): array
    {
        return [
            'id' => $model->id,
            'version' => $model->version,
            'history' => $model->history,
            'event' => $model->event,
            'manual' => (bool) $model->manual,
            'status' => $model->status,
            'exit_code' => $model->exit_code,
            'duration_ms' => $model->duration_ms,
            'output_preview' => mb_substr((string) $model->output, 0, self::PREVIEW_LENGTH),
            'errors_preview' => mb_substr((string) $model->errors, 0, self::PREVIEW_LENGTH),
            'created_at' => $model->created_at,
        ];
    }
}
