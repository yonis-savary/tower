<?php

namespace App\Requests;

use App\Domain\Event\PayloadTemplate;
use Cube\Web\Http\Rules\Param;

class CreateQuickActionRequest extends TriggerEventRequest
{
    public function getRules(): array
    {
        return [
            'name' => Param::string()->withValueCondition(
                fn ($name) => '' !== (string) $name && mb_strlen((string) $name) <= 100,
                '{key} must contain between 1 and 100 characters'
            ),
            'description' => Param::string(nullable: true)->withValueCondition(
                fn ($description) => null === $description || mb_strlen((string) $description) <= 255,
                '{key} must contain at most 255 characters'
            )->optional(),
            'type' => self::typeRule(),
            // Kept as text : its parameters may stand where only a JSON value can
            'payload' => Param::string()->withValueCondition(
                fn ($payload) => strlen((string) $payload) <= self::MAX_PAYLOAD_BYTES && PayloadTemplate::isObjectTemplate((string) $payload),
                '{key} must be a JSON object of 16 KiB at most, once each parameter is replaced by a value'
            )->withValueCondition(
                fn ($payload) => [] === PayloadTemplate::conflictingDefaults((string) $payload),
                '{key} gives two different defaults to one parameter'
            ),
        ];
    }
}
