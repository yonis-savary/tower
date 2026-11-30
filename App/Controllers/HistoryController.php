<?php

namespace App\Controllers;

use App\Domain\History\HistoryService;
use App\Mcp\McpTool;
use App\Middlewares\IsAuthenticated;
use App\Requests\ListHistoryRequest;
use App\Resources\EventDeliveryResource;
use App\Resources\HistoryResource;
use App\Resources\RecentEventResource;
use Cube\Data\OpenAPI\Attributes\Endpoint;
use Cube\Data\OpenAPI\Attributes\RawResponse;
use Cube\Data\OpenAPI\Attributes\ResourceResponse;
use Cube\Security\Authentication;
use Cube\Web\Controller;
use Cube\Web\Http\Request;
use Cube\Web\Http\Response;
use Cube\Web\Http\StatusCode;
use Cube\Web\Router\Route;
use Cube\Web\Router\Router;

use function App\currentWorkspaceId;

class HistoryController extends Controller
{
    private const RECENT_LIMIT = 15;

    public function __construct(
        protected HistoryService $history,
    ) {}

    public function routes(Router $router): void
    {
        $router->group('/api', middlewares: [IsAuthenticated::class], routes: [
            Route::get('/history', [self::class, 'list']),
            Route::get('/history/events', [self::class, 'recentEvents']),
            Route::get('/history/{int:line}/deliveries', [self::class, 'deliveries']),
        ]);
    }

    #[Endpoint('List history', 'The history of the current workspace, newest first, by pages of 50 lines. A line with `children` has lines listed under it (the events of a beacon under its creation) : give its id as `parent` to read them', 'listHistory')]
    #[ResourceResponse(HistoryResource::class, isArray: true, description: 'The lines older than `before`, or the latest ones')]
    #[McpTool('list_history')]
    public function list(ListHistoryRequest $request): Response
    {
        return Response::json(HistoryResource::of($this->history->page(currentWorkspaceId(), $request->validated('before'), $request->validated('parent'))));
    }

    #[Endpoint('List recent events', 'The last events sent to the devices of the current workspace, newest first, with how their deliveries went', 'listRecentEvents')]
    #[ResourceResponse(RecentEventResource::class, isArray: true, description: 'The last 15 events')]
    public function recentEvents(Request $request): Response
    {
        return Response::json(RecentEventResource::of($this->history->recentEvents(currentWorkspaceId(), self::RECENT_LIMIT)));
    }

    #[Endpoint('List event deliveries', 'The devices an event of the history was sent to, with their response', 'listEventDeliveries')]
    #[ResourceResponse(EventDeliveryResource::class, isArray: true, description: 'One delivery per contacted device')]
    #[RawResponse(['error' => 'History line not found'], responseCode: StatusCode::NOT_FOUND, description: 'No such line in the current workspace')]
    #[McpTool('list_event_deliveries')]
    public function deliveries(Request $request, int $line): Response
    {
        $history = $this->history->find(currentWorkspaceId(), $line);
        if (!$history)
            return Response::json(['error' => 'History line not found'], StatusCode::NOT_FOUND);

        return Response::json(EventDeliveryResource::of($this->history->deliveriesOf($history)));
    }
}
