<?php

namespace App\Requests;

use Cube\Web\Http\Rules\Param;

class ListHistoryRequest extends HistoryRequest
{
    public function getRules(): array
    {
        return [
            ...parent::getRules(),
            'parent' => Param::integer()->optional(),
        ];
    }
}
