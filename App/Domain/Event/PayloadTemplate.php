<?php

namespace App\Domain\Event;

class PayloadTemplate
{
    // The default ends at the first }}, on the same line
    private const PLACEHOLDER = '/\{\{\s*([A-Za-z_][A-Za-z0-9_]*)\s*(?:=\s*(.*?)\s*)?\}\}/';

    /**
     * @return list<PayloadParameter> In the order of their first use, with the first default given
     */
    public static function parameters(string $template): array
    {
        $parameters = [];
        foreach (self::placeholders($template) as [$name, $default])
            $parameters[$name] = new PayloadParameter($name, ($parameters[$name] ?? null)?->default ?? $default);

        return array_values($parameters);
    }

    /**
     * @return list<string> The parameters given two different defaults
     */
    public static function conflictingDefaults(string $template): array
    {
        $defaults = [];
        foreach (self::placeholders($template) as [$name, $default]) {
            if (null !== $default)
                $defaults[$name][$default] = true;
        }

        return array_keys(array_filter($defaults, fn (array $given) => count($given) > 1));
    }

    // Every parameter replaced by null : only the structure around them is checked
    public static function isObjectTemplate(string $template): bool
    {
        $nulls = array_fill_keys(array_map(fn (PayloadParameter $parameter) => $parameter->name, self::parameters($template)), null);

        return is_string(self::render($template, $nulls, PHP_INT_MAX));
    }

    /**
     * @param array<string,mixed> $values By parameter name : a string is put as is, anything else as JSON
     *
     * @return string|PayloadRefusal The payload, a JSON object of $maxBytes at most
     */
    public static function render(string $template, array $values, int $maxBytes): string|PayloadRefusal
    {
        $parameters = self::parameters($template);
        $names = array_map(fn (PayloadParameter $parameter) => $parameter->name, $parameters);

        $unknown = array_diff(array_keys($values), $names);
        if ([] !== $unknown)
            return new PayloadRefusal('Unknown parameters '.implode(', ', $unknown).', expected '.([] === $names ? 'none' : implode(', ', $names)));

        $text = [];
        foreach ($parameters as $parameter)
            $text[$parameter->name] = array_key_exists($parameter->name, $values) ? self::text($values[$parameter->name]) : $parameter->default;

        $missing = array_keys(array_filter($text, fn (?string $value) => null === $value));
        if ([] !== $missing)
            return new PayloadRefusal('Missing values for '.implode(', ', $missing));

        // Replaced as text : quoted, a value stays a string, bare it is read as JSON
        $payload = preg_replace_callback(self::PLACEHOLDER, fn (array $match) => $text[$match[1]], $template);
        if (!json_decode($payload) instanceof \stdClass)
            return new PayloadRefusal("The values do not give a JSON object : {$payload}");
        if (strlen($payload) > $maxBytes)
            return new PayloadRefusal('The values give '.strlen($payload)." bytes, {$maxBytes} at most");

        return $payload;
    }

    /**
     * @return list<array{0: string, 1: ?string}> The name and the default of each placeholder
     */
    private static function placeholders(string $template): array
    {
        preg_match_all(self::PLACEHOLDER, $template, $matches, PREG_SET_ORDER | PREG_UNMATCHED_AS_NULL);

        return array_map(fn (array $match) => [$match[1], $match[2] ?? null], $matches);
    }

    private static function text(mixed $value): string
    {
        return is_string($value) ? $value : json_encode($value, JSON_UNESCAPED_SLASHES | JSON_UNESCAPED_UNICODE);
    }
}
