<?php

namespace App\Requests;

use App\Domain\LiveHandler\LiveHandlerService;
use Cube\Web\Http\Request;
use Cube\Web\Http\Rules\Param;

class LiveHandlerOrderRequest extends Request
{
    public function getRules(): array
    {
        return [
            'handlers' => Param::array(Param::integer())->maxSize(LiveHandlerService::MAX_HANDLERS),
        ];
    }
}
