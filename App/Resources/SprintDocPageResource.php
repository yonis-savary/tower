<?php

namespace App\Resources;

use App\Models\SprintDocPage;
use Cube\Data\Models\Model;
use Cube\Data\Models\ModelResource;

/**
 * @extends ModelResource<SprintDocPage>
 */
class SprintDocPageResource extends ModelResource
{
    public static function getModelClass(): string
    {
        return SprintDocPage::class;
    }

    /**
     * @param SprintDocPage $model
     */
    public function toArray(Model $model): array
    {
        return [
            'id' => $model->id,
            'page' => $model->page,
            'title' => $model->loadMissing('_page')->_page->title,
        ];
    }
}
