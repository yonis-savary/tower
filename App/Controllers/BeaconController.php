<?php

namespace App\Controllers;

use App\Domain\AccessKey\Connector\ConnectorPackager;
use App\Domain\Beacon\BeaconService;
use App\Mcp\McpTool;
use App\Middlewares\IsAuthenticated;
use App\Requests\CreateBeaconRequest;
use App\Resources\BeaconResource;
use Cube\Data\OpenAPI\Attributes\Endpoint;
use Cube\Data\OpenAPI\Attributes\ObjectResponse;
use Cube\Data\OpenAPI\Attributes\RawResponse;
use Cube\Data\OpenAPI\Attributes\ResourceResponse;
use Cube\Data\OpenAPI\Attributes\ResourceSchema;
use Cube\Security\Authentication;
use Cube\Web\Controller;
use Cube\Web\Http\Request;
use Cube\Web\Http\Response;
use Cube\Web\Http\StatusCode;
use Cube\Web\Router\Route;
use Cube\Web\Router\Router;

use function App\currentWorkspaceId;

class BeaconController extends Controller
{
    public function __construct(
        protected Authentication $authentication,
        protected BeaconService $beacons,
        protected ConnectorPackager $connector,
    ) {}

    public function routes(Router $router): void
    {
        $router->group('/api', middlewares: [IsAuthenticated::class], routes: [
            Route::get('/beacons', [self::class, 'list']),
            Route::post('/beacons', [self::class, 'create']),
            Route::post('/beacons/{int:beacon}/expire', [self::class, 'expire']),
        ]);
    }

    #[Endpoint('List beacons', 'The beacons of the current workspace, newest first, active or expired : their webhooks, their expiry, the number of events they received, and `history`, the line to give as `parent` to listHistory to read those events', 'listBeacons')]
    #[ResourceResponse(BeaconResource::class, isArray: true, with: ['webhooks'], description: 'The beacons')]
    #[McpTool('list_beacons')]
    public function list(Request $request): Response
    {
        return Response::json(BeaconResource::of($this->beacons->listFor(currentWorkspaceId())));
    }

    #[Endpoint('Create beacon', 'Opens a beacon for 1 to 168 hours, to react to an outside application (a probe in an app calling Tower). It gets its own webhooks (1 to 5, name and event types) and its own connector configuration, which receives the events of the beacon. Closed by default, it can be opened to the workspace, each way on its own : `receive_workspace` lists the patterns of the workspace events its configuration also receives (a live handler answering `test.a` with `test.b` reaches it with ["test.b"]) ; `emit_to_workspace` sends the events of the beacon (the calls of its webhooks, the next events of its connector) to the whole workspace too : its devices, notifications and live handlers. Open it only as far as the user needs. The answer is the only one giving the secrets : each webhook is called with POST on the address of Tower followed by its `path`, with its secret in the `X-Tower-Secret` header and a JSON object as body ; `config` is the `config.json` of the connector (`python3 tower-connector.pyz config.json --handler "<command>"`), whose handlers stay on the device. A workspace has 5 active beacons at most. When the beacon expires, its webhooks answer 410 and its connectors are disconnected', 'createBeacon')]
    #[ObjectResponse([
        'beacon' => new ResourceSchema(BeaconResource::class, ['webhooks']),
        'webhooks' => [['id' => 4, 'name' => 'Laravel probe', 'path' => '/api/hooks/0b6f1c1e-7f0a-4b5e-9c1d-2a3b4c5d6e7f', 'secret' => 'whsec_abcdef']],
        'config' => ['tower_url' => 'ws://localhost:8088/devices', 'client_id' => 'twr_abcdef', 'secret' => 'abcdef'],
    ], responseCode: StatusCode::CREATED, description: 'The beacon, the secrets of its webhooks and its connector configuration')]
    #[RawResponse(['error' => 'The workspace already has 5 active beacons'], responseCode: StatusCode::CONFLICT, description: 'Expire a beacon before opening another one')]
    #[McpTool('create_beacon', write: true)]
    public function create(CreateBeaconRequest $request): Response
    {
        $validated = $request->validated();
        $created = $this->beacons->create(
            currentWorkspaceId(),
            $this->authentication->userId(),
            $validated['name'],
            $validated['hours'],
            $validated['webhooks'],
            $validated['receive_workspace'] ?? null,
            (bool) ($validated['emit_to_workspace'] ?? false),
        );
        if (!$created)
            return Response::json(['error' => 'The workspace already has '.BeaconService::MAX_ACTIVE.' active beacons'], StatusCode::CONFLICT);

        return Response::json([
            'beacon' => BeaconResource::of($created->beacon),
            'webhooks' => array_map(fn (array $webhook) => [
                'id' => $webhook['webhook']->id,
                'name' => $webhook['webhook']->name,
                'path' => '/api/hooks/'.$webhook['webhook']->uuid,
                'secret' => $webhook['secret'],
            ], $created->webhooks),
            'config' => $this->connector->configFor($created->key, $created->keySecret),
        ], StatusCode::CREATED);
    }

    #[Endpoint('Expire beacon', 'Ends a beacon before its expiry, once it is no longer needed : its webhooks answer 410 and its connectors are disconnected. An expired beacon does not open again', 'expireBeacon')]
    #[ResourceResponse(BeaconResource::class, with: ['webhooks'], description: 'The expired beacon')]
    #[RawResponse(['error' => 'Beacon not found'], responseCode: StatusCode::NOT_FOUND, description: 'No such beacon in the current workspace')]
    #[RawResponse(['error' => 'This beacon is already expired'], responseCode: StatusCode::CONFLICT, description: 'The beacon reached its expiry, or was expired before')]
    #[McpTool('expire_beacon', write: true)]
    public function expire(Request $request, int $beacon): Response
    {
        $found = $this->beacons->find(currentWorkspaceId(), $beacon);
        if (!$found)
            return Response::json(['error' => 'Beacon not found'], StatusCode::NOT_FOUND);

        return $this->beacons->expire($found, $this->authentication->userId())
            ? Response::json(BeaconResource::of($found))
            : Response::json(['error' => 'This beacon is already expired'], StatusCode::CONFLICT);
    }
}
