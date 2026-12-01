<?php

namespace App\Controllers;

use App\Domain\Release\DegradedMode;
use App\Middlewares\IsAuthenticated;
use App\Models\User;
use Cube\Data\OpenAPI\Attributes\Endpoint;
use Cube\Data\OpenAPI\Attributes\RawResponse;
use Cube\Web\Controller;
use Cube\Web\Http\Request;
use Cube\Web\Router\Route;
use Cube\Web\Router\Router;

class HealthController extends Controller
{
    public function __construct(
        protected DegradedMode $degradedMode,
    ) {}

    public function routes(Router $router): void
    {
        $router->group('/api', routes: [
            Route::get('/health', [self::class, 'health']),
        ]);
        $router->group('/api', middlewares: [IsAuthenticated::class], routes: [
            Route::get('/release', [self::class, 'release']),
        ]);
    }

    #[Endpoint('Health', 'Answers 200 once the application boots and reaches its database : the check that follows a deployment (Docker/release.sh)', 'health')]
    #[RawResponse(['status' => 'ok'])]
    public function health(Request $request): array
    {
        User::select()->exists();

        return ['status' => 'ok'];
    }

    #[Endpoint('Release', 'Whether the instance runs in degraded mode : a deploy failed its health checks and the previous release was brought back, until an admin deploys again. `since` is when and `failing` the status the failed release answered, both empty out of degraded mode', 'getRelease')]
    #[RawResponse(['degraded' => true, 'since' => '2026-12-01T17:13:25+00:00', 'failing' => '500'])]
    public function release(Request $request): array
    {
        $degraded = $this->degradedMode->current();

        return ['degraded' => null !== $degraded, 'since' => $degraded['since'] ?? '', 'failing' => $degraded['failing'] ?? ''];
    }
}
