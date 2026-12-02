<?php

namespace App\Resources;

use App\Domain\Event\PayloadParameter;
use App\Domain\Event\PayloadTemplate;
use App\Models\QuickAction;
use Cube\Data\Models\Model;
use Cube\Data\Models\ModelResource;
use Cube\Data\OpenAPI\Attributes\Nullable;

/**
 * @extends ModelResource<QuickAction>
 */
#[Nullable(['description', 'parameters.*.default'])]
class QuickActionResource extends ModelResource
{
    public static function getModelClass(): string
    {
        return QuickAction::class;
    }

    /**
     * @param QuickAction $model
     */
    public function toArray(Model $model): array
    {
        return [
            'id' => $model->id,
            'name' => $model->name,
            'description' => $model->description,
            'type' => $model->type,
            'payload' => $model->payload,
            'parameters' => array_map(fn (PayloadParameter $parameter) => [
                'name' => $parameter->name,
                'default' => $parameter->default,
            ], PayloadTemplate::parameters($model->payload)),
        ];
    }
}
