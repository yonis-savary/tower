<?php

namespace App\Requests;

use Cube\Web\Http\Request;
use Cube\Web\Http\Rules\ObjectParam;
use Cube\Web\Http\Rules\Param;

class CommentPullRequestRequest extends Request
{
    public function getRules(): ObjectParam
    {
        return Param::object([
            'body' => Param::string()->withValueCondition(
                fn ($body) => '' !== (string) $body,
                '{key} must not be empty'
            ),
            'parent' => Param::string()->optional()->withValueCondition(
                fn ($parent) => 1 === preg_match('/^\d+$/', (string) $parent),
                '{key} must be the id of a comment of the pull request'
            )->withTransformer(fn ($parent) => null === $parent ? null : (string) $parent),
            'path' => Param::string()->optional(),
            'line' => Param::integer()->optional()->withValueCondition(
                fn ($line) => $line >= 1,
                '{key} must be a line number, from 1'
            ),
        ])->withCondition(
            fn (array $values) => !isset($values['line']) || isset($values['path']),
            '{key} needs a path for its line'
        )->withCondition(
            fn (array $values) => !isset($values['parent']) || !isset($values['path']),
            '{key} answers a thread, which already gives the file and the line : leave path and line out'
        );
    }
}
