<?php

namespace App\Requests;

use Cube\Web\Http\Request;
use Cube\Web\Http\Rules\Param;

class CreatePullRequestRequest extends Request
{
    public function getRules(): array
    {
        return [
            'title' => Param::string()->withValueCondition(
                fn ($title) => '' !== (string) $title && mb_strlen((string) $title) <= 255,
                '{key} must contain between 1 and 255 characters'
            ),
            'source_branch' => Param::string()->withValueCondition(
                fn ($branch) => '' !== (string) $branch,
                '{key} must be the name of a pushed branch'
            ),
            'target_branch' => Param::string()->optional()->withValueCondition(
                fn ($branch) => '' !== (string) $branch,
                '{key} must be the name of a branch'
            ),
            'description' => Param::string()->optional(),
            'draft' => Param::boolean()->optional(),
        ];
    }
}
