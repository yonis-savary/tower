<?php

namespace App\Sandbox;

use Cube\Web\Http\HttpClient;
use Cube\Web\Http\Request;
use Cube\Web\Http\StatusCode;

class SandboxClient extends HttpClient
{
    private const BUSY_STATUSES = [StatusCode::TOO_MANY_REQUESTS, StatusCode::SERVICE_UNAVAILABLE];
    private const MARGIN_SECONDS = 15;

    public function __construct(
        protected SandboxConfiguration $configuration,
    ) {}

    public function baseURL(): ?string
    {
        return 'http://sandbox';
    }

    public function baseUnixSocket(): ?string
    {
        return $this->configuration->socketPath;
    }

    /**
     * @param array<string,mixed> $message
     *
     * @throws SandboxBusy
     */
    public function run(string $pair, string $language, string $source, array $message, ?string $towerToken): SandboxRun
    {
        if (!$this->configuration->isEnabled())
            return SandboxRun::unavailable('The sandbox is not set up on this server : SANDBOX_TOKEN is empty');

        $body = [
            'pair' => $pair,
            'language' => $language,
            'source' => $source,
            'event' => $message,
            'timeout' => $this->configuration->timeoutSeconds,
            'tower_token' => $towerToken,
        ];
        $request = new Request('POST', '/runs', headers: [
            'content-type' => 'application/json',
            'authorization' => 'Bearer '.$this->configuration->token,
        ], body: json_encode($body, JSON_THROW_ON_ERROR | JSON_UNESCAPED_SLASHES | JSON_UNESCAPED_UNICODE));

        try {
            $response = $this->fetch($request, timeout: $this->configuration->timeoutSeconds + self::MARGIN_SECONDS, logFlags: 0);
        } catch (\RuntimeException $error) {
            return SandboxRun::unavailable("The sandbox cannot be reached : {$error->getMessage()}");
        }

        $answer = json_decode($response->getBody(), true);
        $status = $response->getStatusCode();
        if (in_array($status, self::BUSY_STATUSES, true))
            throw new SandboxBusy($answer['error'] ?? "The sandbox answered {$status}");
        if (StatusCode::OK !== $status || !is_array($answer))
            return SandboxRun::unavailable(sprintf('The sandbox answered %d : %s', $status, $answer['error'] ?? substr($response->getBody(), 0, 500)));

        return SandboxRun::fromAnswer($answer);
    }
}
