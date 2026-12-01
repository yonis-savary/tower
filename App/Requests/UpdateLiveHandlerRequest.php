<?php

namespace App\Requests;

use App\Requests\Rules\LiveHandlerFields;
use Cube\Web\Http\Request;
use Cube\Web\Http\Rules\Param;

class UpdateLiveHandlerRequest extends Request
{
    public function getRules(): array
    {
        return [
            'name' => LiveHandlerFields::name()->optional(),
            'language' => LiveHandlerFields::language()->optional(),
            'source' => LiveHandlerFields::source()->optional(),
            'config' => LiveHandlerFields::config()->optional(),
            'listen' => LiveHandlerFields::listen()->optional(),
            'enabled' => Param::boolean()->optional(),
        ];
    }
}
