<?php

namespace App\Requests;

use Cube\Web\Http\Request;
use Cube\Web\Http\Rules\Param;

class ResolvePullRequestThreadRequest extends Request
{
    public function getRules(): array
    {
        return [
            'resolved' => Param::boolean(),
        ];
    }
}
