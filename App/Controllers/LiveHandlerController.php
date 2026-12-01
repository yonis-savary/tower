<?php

namespace App\Controllers;

use App\Domain\LiveHandler\LiveHandlerContent;
use App\Domain\LiveHandler\LiveHandlerRunner;
use App\Domain\LiveHandler\LiveHandlerService;
use App\Mcp\McpTool;
use App\Middlewares\IsAuthenticated;
use App\Models\LiveHandler;
use App\Requests\LiveHandlerOrderRequest;
use App\Requests\LiveHandlerRequest;
use App\Requests\LiveHandlerRunsRequest;
use App\Requests\RunLiveHandlerRequest;
use App\Requests\UpdateLiveHandlerRequest;
use App\Resources\LiveHandlerDetailResource;
use App\Resources\LiveHandlerResource;
use App\Resources\LiveHandlerRunDetailResource;
use App\Resources\LiveHandlerRunResource;
use App\Resources\LiveHandlerVersionDetailResource;
use App\Resources\LiveHandlerVersionResource;
use App\Sandbox\SandboxBusy;
use App\Sandbox\SandboxConfiguration;
use Cube\Data\OpenAPI\Attributes\Endpoint;
use Cube\Data\OpenAPI\Attributes\NoContentResponse;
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

class LiveHandlerController extends Controller
{
    public function __construct(
        protected Authentication $authentication,
        protected LiveHandlerService $handlers,
        protected LiveHandlerRunner $runner,
        protected SandboxConfiguration $sandbox,
    ) {}

    public function routes(Router $router): void
    {
        $router->group('/api/live-handlers', middlewares: [IsAuthenticated::class], routes: [
            Route::get('/', [self::class, 'list']),
            Route::post('/', [self::class, 'create']),
            Route::put('/order', [self::class, 'reorder']),
            Route::get('/sandbox', [self::class, 'sandbox']),
            Route::get('/{int:handler}', [self::class, 'read']),
            Route::put('/{int:handler}', [self::class, 'update']),
            Route::delete('/{int:handler}', [self::class, 'delete']),
            Route::get('/{int:handler}/versions', [self::class, 'listVersions']),
            Route::get('/{int:handler}/versions/{int:version}', [self::class, 'readVersion']),
            Route::post('/{int:handler}/versions/{int:version}/restore', [self::class, 'restoreVersion']),
            Route::get('/{int:handler}/runs', [self::class, 'listRuns']),
            Route::post('/{int:handler}/runs', [self::class, 'run']),
            Route::get('/{int:handler}/runs/{int:run}', [self::class, 'readRun']),
        ]);
    }

    #[Endpoint('List live handlers', 'The live handlers of the user in the current workspace, in the order they run for an event, without their source : `get_live_handler` gives it. `last_run` is the status of the latest run', 'listLiveHandlers')]
    #[ResourceResponse(LiveHandlerResource::class, isArray: true, description: 'The live handlers')]
    #[McpTool('list_live_handlers')]
    public function list(Request $request): Response
    {
        return Response::json(LiveHandlerResource::of($this->handlers->handlersOf(currentWorkspaceId(), $this->authentication->userId())));
    }

    #[Endpoint('Create live handler', 'Adds a live handler, run by Tower in a sandbox for each event of the current workspace matching `listen` (patterns with * and ?). `language` is `json` : `source` is a HandlerJSON object of event patterns, as the `handlers` section of a connector (a command, a list of commands, or {run, response, next}) ; or `python` : `source` is a script reading the event on its standard input, with `config` (a JSON object) in it, and the `tower` module to read the workspace (`tower.call(tool, **arguments)` calls the read tools of this server) and send next events (`tower.emit(type, payload)`). It runs after the other handlers of the user. Try it with `run_live_handler`', 'createLiveHandler')]
    #[ResourceResponse(LiveHandlerDetailResource::class, responseCode: StatusCode::CREATED, description: 'The live handler')]
    #[RawResponse(['error' => '"deploy.*" must run a command or a list of 1 to 10 commands'], responseCode: StatusCode::UNPROCESSABLE_CONTENT, description: 'An invalid field, a HandlerJSON source the connector engine would refuse, or too many handlers')]
    #[McpTool('create_live_handler', write: true)]
    public function create(LiveHandlerRequest $request): Response
    {
        $validated = $request->validated();
        $workspace = currentWorkspaceId();
        $user = $this->authentication->userId();
        if ($this->handlers->countOf($workspace, $user) >= LiveHandlerService::MAX_HANDLERS)
            return $this->refused('A user has '.LiveHandlerService::MAX_HANDLERS.' live handlers at most in a workspace');

        $content = new LiveHandlerContent($validated['name'], $validated['language'], $validated['source'], $validated['config'] ?? [], $validated['listen']);
        if ($error = $content->sourceError())
            return $this->refused($error);

        $handler = $this->handlers->create($workspace, $user, $content, $validated['enabled'] ?? true);

        return Response::json(LiveHandlerDetailResource::of($handler), StatusCode::CREATED);
    }

    #[Endpoint('Live handler sandbox', 'Whether this server runs live handlers : without the sandbox, they can be written but never run', 'getLiveHandlerSandbox')]
    #[RawResponse(['enabled' => true], description: 'enabled is false while SANDBOX_TOKEN is empty')]
    public function sandbox(Request $request): Response
    {
        return Response::json(['enabled' => $this->sandbox->isEnabled()]);
    }

    #[Endpoint('Reorder live handlers', 'Sets the order the live handlers of the user run in for an event : `handlers` lists the ids of every one of them, first to run first', 'reorderLiveHandlers')]
    #[ResourceResponse(LiveHandlerResource::class, isArray: true, description: 'The live handlers, in their new order')]
    #[RawResponse(['error' => 'handlers must list every live handler of the user once'], responseCode: StatusCode::UNPROCESSABLE_CONTENT, description: 'The list misses a handler, repeats one, or names another')]
    #[McpTool('reorder_live_handlers', write: true)]
    public function reorder(LiveHandlerOrderRequest $request): Response
    {
        $workspace = currentWorkspaceId();
        $user = $this->authentication->userId();
        if (!$this->handlers->reorder($workspace, $user, array_map('intval', $request->validated('handlers'))))
            return $this->refused('handlers must list every live handler of the user once');

        return Response::json(LiveHandlerResource::of($this->handlers->handlersOf($workspace, $user)));
    }

    #[Endpoint('Get live handler', 'A live handler of the user, with its `source` and its `config`', 'getLiveHandler')]
    #[ResourceResponse(LiveHandlerDetailResource::class, description: 'The live handler')]
    #[RawResponse(['error' => 'Live handler not found'], responseCode: StatusCode::NOT_FOUND, description: 'No such live handler of the user in the current workspace')]
    #[McpTool('get_live_handler')]
    public function read(Request $request, int $handler): Response
    {
        $found = $this->findHandler($handler);

        return $found ? Response::json(LiveHandlerDetailResource::of($found)) : $this->handlerNotFound();
    }

    #[Endpoint('Update live handler', 'Changes the fields given, the others are kept. A change of `name`, `language`, `source`, `config` or `listen` makes a new version, applied to the next event ; `enabled` pauses or resumes the handler. `list_live_handler_versions` lists the previous versions', 'updateLiveHandler')]
    #[ResourceResponse(LiveHandlerDetailResource::class, description: 'The live handler')]
    #[RawResponse(['error' => 'Live handler not found'], responseCode: StatusCode::NOT_FOUND, description: 'No such live handler of the user in the current workspace')]
    #[RawResponse(['error' => 'the source is not valid JSON : Syntax error'], responseCode: StatusCode::UNPROCESSABLE_CONTENT, description: 'An invalid field, or a HandlerJSON source the connector engine would refuse')]
    #[McpTool('update_live_handler', write: true)]
    public function update(UpdateLiveHandlerRequest $request, int $handler): Response
    {
        $validated = $request->validated();
        $found = $this->findHandler($handler);
        if (!$found)
            return $this->handlerNotFound();

        $content = $this->handlers->contentOf($found)->with(
            name: $validated['name'] ?? null,
            language: $validated['language'] ?? null,
            source: $validated['source'] ?? null,
            config: $validated['config'] ?? null,
            listen: $validated['listen'] ?? null,
        );
        if ($error = $content->sourceError())
            return $this->refused($error);

        return Response::json(LiveHandlerDetailResource::of($this->handlers->update($found, $content, $validated['enabled'] ?? null)));
    }

    #[Endpoint('Delete live handler', 'Deletes a live handler of the user, with its versions and its runs', 'deleteLiveHandler')]
    #[NoContentResponse('The live handler is deleted')]
    #[RawResponse(['error' => 'Live handler not found'], responseCode: StatusCode::NOT_FOUND, description: 'No such live handler of the user in the current workspace')]
    public function delete(Request $request, int $handler): Response
    {
        $found = $this->findHandler($handler);
        if (!$found)
            return $this->handlerNotFound();

        $this->handlers->delete($found);

        return Response::noContent();
    }

    #[Endpoint('List live handler versions', 'The versions of a live handler, newest first, without their source : `get_live_handler_version` gives it. `origin` is `mcp` for a version written by an agent', 'listLiveHandlerVersions')]
    #[ResourceResponse(LiveHandlerVersionResource::class, isArray: true, description: 'The versions')]
    #[RawResponse(['error' => 'Live handler not found'], responseCode: StatusCode::NOT_FOUND, description: 'No such live handler of the user in the current workspace')]
    #[McpTool('list_live_handler_versions')]
    public function listVersions(Request $request, int $handler): Response
    {
        $found = $this->findHandler($handler);

        return $found ? Response::json(LiveHandlerVersionResource::of($this->handlers->versionsOf($found))) : $this->handlerNotFound();
    }

    #[Endpoint('Get live handler version', 'One version of a live handler, with its `source` and its `config`', 'getLiveHandlerVersion')]
    #[ResourceResponse(LiveHandlerVersionDetailResource::class, description: 'The version')]
    #[RawResponse(['error' => 'Version not found'], responseCode: StatusCode::NOT_FOUND, description: 'No such live handler of the user, or no such version of it')]
    #[McpTool('get_live_handler_version')]
    public function readVersion(Request $request, int $handler, int $version): Response
    {
        $found = $this->findHandler($handler);
        $foundVersion = $found ? $this->handlers->findVersion($found, $version) : null;

        return $foundVersion ? Response::json(LiveHandlerVersionDetailResource::of($foundVersion)) : $this->versionNotFound();
    }

    #[Endpoint('Restore live handler version', 'Makes a former version the current one, as a new version : nothing is lost', 'restoreLiveHandlerVersion')]
    #[ResourceResponse(LiveHandlerDetailResource::class, description: 'The live handler')]
    #[RawResponse(['error' => 'Version not found'], responseCode: StatusCode::NOT_FOUND, description: 'No such live handler of the user, or no such version of it')]
    #[McpTool('restore_live_handler_version', write: true)]
    public function restoreVersion(Request $request, int $handler, int $version): Response
    {
        $found = $this->findHandler($handler);
        $foundVersion = $found ? $this->handlers->findVersion($found, $version) : null;
        if (!$foundVersion)
            return $this->versionNotFound();

        return Response::json(LiveHandlerDetailResource::of($this->handlers->restore($found, $foundVersion)));
    }

    #[Endpoint('List live handler runs', 'The runs of a live handler, newest first, 50 at a time : `before` (a run id) reads the next page, `status` keeps one status (succeeded, failed, timeout, killed, unavailable). Outputs are cut to 300 characters : `get_live_handler_run` gives them whole', 'listLiveHandlerRuns')]
    #[ResourceResponse(LiveHandlerRunResource::class, isArray: true, description: 'The runs')]
    #[RawResponse(['error' => 'Live handler not found'], responseCode: StatusCode::NOT_FOUND, description: 'No such live handler of the user in the current workspace')]
    #[McpTool('list_live_handler_runs')]
    public function listRuns(LiveHandlerRunsRequest $request, int $handler): Response
    {
        $validated = $request->validated();
        $found = $this->findHandler($handler);
        if (!$found)
            return $this->handlerNotFound();

        return Response::json(LiveHandlerRunResource::of($this->handlers->runsOf($found, $validated['before'] ?? null, $validated['status'] ?? null)));
    }

    #[Endpoint('Get live handler run', 'One run of a live handler : its whole `output` (standard output, or the response of HandlerJSON), its `errors` (standard error) and the `next` events it sent', 'getLiveHandlerRun')]
    #[ResourceResponse(LiveHandlerRunDetailResource::class, description: 'The run')]
    #[RawResponse(['error' => 'Run not found'], responseCode: StatusCode::NOT_FOUND, description: 'No such live handler of the user, or no such run of it')]
    #[McpTool('get_live_handler_run')]
    public function readRun(Request $request, int $handler, int $run): Response
    {
        $found = $this->findHandler($handler);
        $foundRun = $found ? $this->handlers->findRun($found, $run) : null;

        return $foundRun ? Response::json(LiveHandlerRunDetailResource::of($foundRun)) : Response::json(['error' => 'Run not found'], StatusCode::NOT_FOUND);
    }

    #[Endpoint('Run live handler', 'Runs a live handler once, now, with an event of your choice (`type`, `payload`), even when it is paused or does not listen to that type : nothing is sent to the devices, and its next events are reported in the run without being sent. Answers when the run ends, a minute at most', 'runLiveHandler')]
    #[ResourceResponse(LiveHandlerRunDetailResource::class, responseCode: StatusCode::CREATED, description: 'The run')]
    #[RawResponse(['error' => 'Live handler not found'], responseCode: StatusCode::NOT_FOUND, description: 'No such live handler of the user in the current workspace')]
    #[RawResponse(['error' => 'Another run of your live handlers is in progress, try again'], responseCode: StatusCode::CONFLICT, description: 'A handler of the user is already running')]
    #[McpTool('run_live_handler', write: true)]
    public function run(RunLiveHandlerRequest $request, int $handler): Response
    {
        $validated = $request->validated();
        $found = $this->findHandler($handler);
        if (!$found)
            return $this->handlerNotFound();

        try {
            $run = $this->runner->runManually($found, $validated['type'], $validated['payload'] ?? []);
        } catch (SandboxBusy) {
            return Response::json(['error' => 'Another run of your live handlers is in progress, try again'], StatusCode::CONFLICT);
        }

        return Response::json(LiveHandlerRunDetailResource::of($run), StatusCode::CREATED);
    }

    private function findHandler(int $handler): ?LiveHandler
    {
        return $this->handlers->find(currentWorkspaceId(), $this->authentication->userId(), $handler);
    }

    private function handlerNotFound(): Response
    {
        return Response::json(['error' => 'Live handler not found'], StatusCode::NOT_FOUND);
    }

    private function versionNotFound(): Response
    {
        return Response::json(['error' => 'Version not found'], StatusCode::NOT_FOUND);
    }

    private function refused(string $error): Response
    {
        return Response::json(['error' => $error], StatusCode::UNPROCESSABLE_CONTENT);
    }
}
