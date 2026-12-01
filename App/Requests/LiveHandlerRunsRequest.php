<?php

namespace App\Requests;

use App\Sandbox\SandboxRun;
use Cube\Web\Http\Request;
use Cube\Web\Http\Rules\Param;

class LiveHandlerRunsRequest extends Request
{
    public function getRules(): array
    {
        return [
            'before' => Param::integer()->optional(),
            'status' => Param::string()->inArray(SandboxRun::STATUSES)->optional(),
        ];
    }
}
