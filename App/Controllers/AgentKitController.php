<?php

namespace App\Controllers;

use App\Domain\AgentKit\AgentKitFile;
use App\Domain\AgentKit\AgentKitService;
use App\Mcp\McpTool;
use App\Middlewares\IsAuthenticated;
use Cube\Data\OpenAPI\Attributes\Endpoint;
use Cube\Data\OpenAPI\Attributes\RawResponse;
use Cube\Web\Controller;
use Cube\Web\Http\Request;
use Cube\Web\Http\Response;
use Cube\Web\Http\StatusCode;
use Cube\Web\Router\Route;
use Cube\Web\Router\Router;

class AgentKitController extends Controller
{
    public function __construct(
        protected AgentKitService $kit,
    ) {}

    public function routes(Router $router): void
    {
        $router->group('/api', middlewares: [IsAuthenticated::class], routes: [
            Route::get('/agent-kit', [self::class, 'list']),
            Route::get('/agent-kit/files/{name}', [self::class, 'file']),
        ]);

        // Fetched from a terminal to install or update the kit : it holds no secret
        $router->addRoutes(
            Route::get('/api/agent-kit/archive', [self::class, 'archive']),
        );
    }

    #[Endpoint('List agent kit', 'The guidelines and skills that prepare an agent to work with Tower : how Tower, its events and its connectors work, and how to use a beacon. Read one with getAgentKitFile', 'listAgentKit')]
    #[RawResponse([['name' => 'tower-beacons', 'kind' => 'skill', 'path' => 'skills/tower-beacons/SKILL.md', 'description' => 'Opens a Tower beacon to react to an outside application']], description: 'The files of the kit, guidelines first')]
    #[McpTool('list_agent_kit')]
    public function list(Request $request): Response
    {
        return Response::json(array_map(fn (AgentKitFile $file) => [
            'name' => $file->name,
            'kind' => $file->kind,
            'path' => $file->path,
            'description' => $file->description,
        ], $this->kit->files()));
    }

    #[Endpoint('Get agent kit file', 'One guideline or skill of the agent kit, in Markdown, by its name (tower_guidelines, tower-beacons…)', 'getAgentKitFile')]
    #[RawResponse(mimeType: 'text/markdown', description: 'The file')]
    #[RawResponse(['error' => 'File not found'], responseCode: StatusCode::NOT_FOUND, description: 'No such file in the kit')]
    #[McpTool('get_agent_kit_file')]
    public function file(Request $request, string $name): Response
    {
        $file = $this->kit->find($name);
        if (!$file)
            return Response::json(['error' => 'File not found'], StatusCode::NOT_FOUND);

        return new Response(StatusCode::OK, $file->content, [
            'Content-Type' => 'text/markdown; charset=utf-8',
            'Content-Disposition' => 'attachment; filename="'.basename($file->path).'"',
        ]);
    }

    #[Endpoint('Download agent kit', 'Every guideline and skill of the agent kit in a zip, laid out as an agent reads them, with the connector when it is built into this image. Needs no session, so that a terminal command installs or updates the kit', 'downloadAgentKit')]
    #[RawResponse(mimeType: 'application/zip', description: AgentKitService::ARCHIVE_NAME)]
    public function archive(Request $request): Response
    {
        return new Response(StatusCode::OK, $this->kit->archive(), [
            'Content-Type' => 'application/zip',
            'Content-Disposition' => 'attachment; filename="'.AgentKitService::ARCHIVE_NAME.'"',
        ]);
    }
}
