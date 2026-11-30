<?php

namespace App\Requests;

use Cube\Web\Http\Request;
use Cube\Web\Http\Rules\Param;

class AddSprintDocPageRequest extends Request
{
    public function getRules(): array
    {
        return [
            'page' => Param::integer(),
        ];
    }
}
