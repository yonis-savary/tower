<?php

namespace App\Resources;

use App\Domain\History\HistoryService;
use App\Models\History;
use Cube\Data\Models\Model;
use Cube\Data\Models\ModelResource;
use Cube\Data\OpenAPI\Attributes\Nullable;

/**
 * @extends ModelResource<History>
 */
#[Nullable(['parent'])]
class HistoryResource extends ModelResource
{
    public function __construct(
        protected HistoryService $history,
    ) {}

    public static function getModelClass(): string
    {
        return History::class;
    }

    /**
     * @param History $model
     */
    public function toArray(Model $model): array
    {
        return [
            'id' => $model->id,
            'type' => $model->type,
            'origin' => $model->origin,
            'parent' => $model->parent,
            'children' => null === $model->parent ? $this->history->countChildren($model->id) : 0,
            'details' => $model->details,
            'created_at' => $model->created_at,
        ];
    }
}
