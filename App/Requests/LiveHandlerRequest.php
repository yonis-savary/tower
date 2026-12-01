<?php

namespace App\Requests;

use App\Requests\Rules\LiveHandlerFields;
use Cube\Web\Http\Request;
use Cube\Web\Http\Rules\Param;

class LiveHandlerRequest extends Request
{
    public function getRules(): array
    {
        return [
            'name' => LiveHandlerFields::name(),
            'language' => LiveHandlerFields::language(),
            'source' => LiveHandlerFields::source(),
            'config' => LiveHandlerFields::config()->optional(),
            'listen' => LiveHandlerFields::listen(),
            'enabled' => Param::boolean()->optional(),
        ];
    }
}
