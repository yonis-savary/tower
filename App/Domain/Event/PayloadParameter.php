<?php

namespace App\Domain\Event;

final class PayloadParameter
{
    /**
     * @param ?string $default Its text, null when a value must be given
     */
    public function __construct(
        public readonly string $name,
        public readonly ?string $default,
    ) {}
}
