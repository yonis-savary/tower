<?php

namespace App\Domain\Integrations\Bitbucket;

use App\Domain\Integrations\PullRequestRefusal;
use Cube\Web\Http\HttpClient;
use Cube\Web\Http\Response;

class BitbucketClient extends HttpClient
{
    public function __construct(
        private readonly string $email,
        #[\SensitiveParameter]
        private readonly string $token,
    ) {}

    public function baseURL(): ?string
    {
        return 'https://api.bitbucket.org/2.0';
    }

    public function baseHeaders(): array
    {
        return ['Authorization' => 'Basic '.base64_encode($this->email.':'.$this->token), 'Accept' => 'application/json'];
    }

    public function baseUserAgent(): string
    {
        return 'tower';
    }

    /**
     * @return ?array null on a 404
     */
    public function read(string $path, array $parameters = []): ?array
    {
        $response = $this->get($path, $parameters);

        return match ($response->getStatusCode()) {
            200 => $response->getJSON(),
            404 => null,
            403 => throw new BitbucketForbiddenException($this->describeFailure($response, $path)),
            default => throw new \RuntimeException($this->describeFailure($response, $path)),
        };
    }

    /**
     * @return ?string The body of a text answer (a diff), null on a 404
     */
    public function readText(string $path, array $parameters = []): ?string
    {
        $response = $this->get($path, $parameters, ['Accept' => 'text/plain']);

        return match ($response->getStatusCode()) {
            200 => $response->getBody(),
            404 => null,
            403 => throw new BitbucketForbiddenException($this->describeFailure($response, $path)),
            default => throw new \RuntimeException($this->describeFailure($response, $path)),
        };
    }

    /**
     * @return list<array> The values of every page
     */
    public function readAll(string $path, array $parameters = []): array
    {
        $values = [];
        $page = $this->read($path, $parameters);
        if (null === $page)
            throw new \RuntimeException("Bitbucket does not know {$path}");

        while (true) {
            array_push($values, ...($page['values'] ?? []));
            if (!isset($page['next']))
                return $values;

            $page = $this->read($page['next']);
            if (null === $page)
                return $values;
        }
    }

    /**
     * @return array|PullRequestRefusal The answer, or why Bitbucket refused the change
     */
    public function postChange(string $path, array|object $body): array|PullRequestRefusal
    {
        return $this->changeOutcome($this->postJson($path, $body), $path);
    }

    /**
     * @return array|PullRequestRefusal The answer, or why Bitbucket refused the change
     */
    public function putChange(string $path, array $body): array|PullRequestRefusal
    {
        return $this->changeOutcome($this->putJson($path, $body), $path);
    }

    /**
     * @return array|PullRequestRefusal The answer, or why Bitbucket refused the change
     */
    public function deleteChange(string $path): array|PullRequestRefusal
    {
        return $this->changeOutcome($this->delete($path), $path);
    }

    private function changeOutcome(Response $response, string $path): array|PullRequestRefusal
    {
        $status = $response->getStatusCode();
        // A 204 has no body, and an error page may not be JSON
        $body = json_decode($response->getBody(), true);
        if ($status >= 200 && $status < 300)
            return is_array($body) ? $body : [];

        $message = (string) ($body['error']['message'] ?? $this->describeFailure($response, $path));

        return match ($status) {
            404 => PullRequestRefusal::notFound($message),
            400, 403, 409, 422 => new PullRequestRefusal($message),
            default => throw new \RuntimeException($this->describeFailure($response, $path)),
        };
    }

    private function describeFailure(Response $response, string $path): string
    {
        return 'Bitbucket answered '.$response->getStatusCode().' on '.preg_replace('/\?.*/', '', $path);
    }
}
