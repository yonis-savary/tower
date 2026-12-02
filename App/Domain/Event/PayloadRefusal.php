<?php

namespace App\Domain\Event;

final class PayloadRefusal
{
    public function __construct(
        public readonly string $message,
    ) {}
}
