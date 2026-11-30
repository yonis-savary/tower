<?php

namespace App\Requests;

use App\Domain\Beacon\BeaconService;
use Cube\Web\Http\Request;
use Cube\Web\Http\Rules\Param;

class CreateBeaconRequest extends Request
{
    public function getRules(): array
    {
        return [
            'name' => Param::string()->withValueCondition(
                fn ($name) => '' !== (string) $name && mb_strlen((string) $name) <= 100,
                '{key} must contain between 1 and 100 characters'
            ),
            'hours' => Param::integer()->withValueCondition(
                fn ($hours) => $hours >= BeaconService::MIN_HOURS && $hours <= BeaconService::MAX_HOURS,
                '{key} must be between 1 and 168'
            ),
            'webhooks' => Param::array(Param::object(WebhookRequest::webhookRules()))->withValueCondition(
                fn ($webhooks) => is_array($webhooks) && count($webhooks) >= 1 && count($webhooks) <= BeaconService::MAX_WEBHOOKS,
                '{key} must list between 1 and 5 webhooks'
            ),
        ];
    }
}
