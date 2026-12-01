<?php

namespace App\Requests\Rules;

use App\Domain\LiveHandler\LiveHandlerService;
use App\Requests\ListenRequest;
use Cube\Web\Http\Rules\Param;
use Cube\Web\Http\Rules\Rule;

class LiveHandlerFields
{
    public static function name(): Param
    {
        return Param::string()->withValueCondition(
            fn ($name) => '' !== (string) $name && mb_strlen((string) $name) <= 100,
            '{key} must contain between 1 and 100 characters'
        );
    }

    public static function language(): Param
    {
        return Param::string()->inArray(LiveHandlerService::LANGUAGES);
    }

    public static function source(): Param
    {
        return Param::string(trim: false)->withValueCondition(
            fn ($source) => '' !== trim((string) $source) && strlen((string) $source) <= LiveHandlerService::MAX_SOURCE_BYTES,
            '{key} must not be empty, and weigh '.LiveHandlerService::MAX_SOURCE_BYTES.' bytes at most'
        );
    }

    public static function config(): Param
    {
        return (new Param())->withValueCondition(
            fn ($config) => is_array($config) && ([] === $config || !array_is_list($config)) && strlen((string) json_encode($config)) <= LiveHandlerService::MAX_CONFIG_BYTES,
            '{key} must be a JSON object of '.LiveHandlerService::MAX_CONFIG_BYTES.' bytes at most'
        );
    }

    public static function listen(): Rule
    {
        return ListenRequest::listenRule()->withValueCondition(
            fn ($listen) => is_array($listen) && [] !== $listen,
            '{key} must list at least one event pattern'
        );
    }
}
