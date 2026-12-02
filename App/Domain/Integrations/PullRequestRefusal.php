<?php

namespace App\Domain\Integrations;

final class PullRequestRefusal
{
    /**
     * @param bool $notFound Whether the forge does not know the pull request or the comment
     */
    public function __construct(
        public readonly string $message,
        public readonly bool $notFound = false,
    ) {}

    public static function notFound(string $message = 'Pull request not found'): self
    {
        return new self($message, notFound: true);
    }
}
