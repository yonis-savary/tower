<?php

namespace App\Domain\LiveHandler;

class LiveHandlerContent
{
    /**
     * @param array<string,mixed> $config
     * @param list<string>        $listen
     */
    public function __construct(
        public readonly string $name,
        public readonly string $language,
        public readonly string $source,
        public readonly array $config,
        public readonly array $listen,
    ) {}

    public function with(?string $name = null, ?string $language = null, ?string $source = null, ?array $config = null, ?array $listen = null): self
    {
        return new self($name ?? $this->name, $language ?? $this->language, $source ?? $this->source, $config ?? $this->config, $listen ?? $this->listen);
    }

    public function sourceError(): ?string
    {
        return LiveHandlerService::LANGUAGE_JSON === $this->language ? HandlerJson::errorOf($this->source) : null;
    }

    public function equals(self $other): bool
    {
        return $this->name === $other->name
            && $this->language === $other->language
            && $this->source === $other->source
            && $this->config == $other->config
            && array_values(array_unique($this->listen)) === array_values(array_unique($other->listen));
    }
}
