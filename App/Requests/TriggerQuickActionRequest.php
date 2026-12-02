<?php

namespace App\Requests;

use Cube\Web\Http\Request;
use Cube\Web\Http\Rules\AnyParam;
use Cube\Web\Http\Rules\Param;

class TriggerQuickActionRequest extends Request
{
    public function getRules(): array
    {
        return [
            'values' => Param::anyKeyObject(new AnyParam())->optional(),
        ];
    }
}
