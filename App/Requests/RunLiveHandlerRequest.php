<?php

namespace App\Requests;

use Cube\Web\Http\Request;

class RunLiveHandlerRequest extends Request
{
    public function getRules(): array
    {
        return [
            'type' => TriggerEventRequest::typeRule(),
            'payload' => TriggerEventRequest::objectPayloadRule()->optional(),
        ];
    }
}
