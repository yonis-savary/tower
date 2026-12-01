<?php

namespace Tests\Integration;

use App\Domain\Event\EventService;
use App\Domain\History\HistoryService;
use App\Domain\LiveHandler\LiveHandlerRunner;
use App\Models\ApiToken;
use App\Models\History;
use App\Models\LiveHandler;
use App\Models\LiveHandlerRun;
use App\Models\Workspace;
use App\Queues\LiveHandlerQueue;
use App\Sandbox\SandboxClient;
use App\Sandbox\SandboxConfiguration;
use App\Session\SelectedWorkspace;
use Cube\Env\Configuration;
use Cube\Security\Authentication;
use Cube\Test\CubeTestCase;
use Cube\Web\Http\HttpMockServer;
use Cube\Web\Http\MockServers;
use Cube\Web\Http\Request;
use Cube\Web\Http\Response;
use Cube\Web\Websocket\Broadcast\Broadcast;
use Cube\Web\Websocket\Broadcast\BroadcastConfiguration;

class LiveHandlerTest extends CubeTestCase
{
    private const PASSWORD = 'correct horse battery';
    private const PYTHON = "from tower import tower\nprint(tower.message['event'])\n";

    private Broadcast $originalBroadcast;
    /** @var list<array<string,mixed>> */
    private array $sandboxCalls = [];
    /** @var list<Response|\Closure> */
    private array $sandboxAnswers = [];

    protected function setUp(): void
    {
        parent::setUp();
        Authentication::getInstance()->logout();
        SelectedWorkspace::unset();

        $this->originalBroadcast = Broadcast::getInstance();
        Broadcast::setInstance(new class(new BroadcastConfiguration()) extends Broadcast {
            public function emit(string $event, array $data): bool
            {
                return true;
            }
        });

        MockServers::getInstance()->set(SandboxClient::class, HttpMockServer::fromArray([
            '/runs' => function (Request $request) {
                $body = json_decode($request->getBody(), true);
                $this->sandboxCalls[] = $body;
                $answer = array_shift($this->sandboxAnswers);
                if ($answer instanceof \Closure)
                    $answer = $answer($body);

                return $answer ?? $this->succeeded($body['event']['event']."\n");
            },
        ]));
        Configuration::getInstance()->add(new SandboxConfiguration(token: 'sandbox-test-token'));
        inject(LiveHandlerQueue::class)->flush();
    }

    protected function tearDown(): void
    {
        Broadcast::setInstance($this->originalBroadcast);
        Configuration::getInstance()->add(new SandboxConfiguration());
        parent::tearDown();
    }

    private function succeeded(string $stdout = '', array $next = []): Response
    {
        return Response::json(['status' => 'succeeded', 'exit_code' => 0, 'stdout' => $stdout, 'stderr' => '', 'truncated' => false, 'duration_ms' => 42, 'next' => $next]);
    }

    private function register(string $email = 'alice@example.com'): int
    {
        return $this->postJson('/api/auth/register', ['email' => $email, 'password' => self::PASSWORD])->assertCreated()->json()['id'];
    }

    private function logOut(): void
    {
        $this->post('/api/auth/logout')->assertNoContent();
    }

    private function logIn(string $email): void
    {
        $this->postJson('/api/auth/login', ['email' => $email, 'password' => self::PASSWORD])->assertOk();
    }

    private function createHandler(array $values = []): array
    {
        return $this->postJson('/api/live-handlers', [
            'name' => 'Pipelines',
            'language' => 'python',
            'source' => self::PYTHON,
            'config' => ['repository' => 'api'],
            'listen' => ['pr.*'],
            ...$values,
        ])->assertCreated()->json();
    }

    private function trigger(string $type, array $payload = []): void
    {
        $this->postJson('/api/events', ['type' => $type, 'payload' => json_encode((object) $payload)])->assertNoContent();
    }

    private function processQueue(): void
    {
        $queue = inject(LiveHandlerQueue::class);
        while ($queue->processNext());
    }

    private function handlerEvents(): array
    {
        return History::select()
            ->where('origin', HistoryService::ORIGIN_LIVE_HANDLER)
            ->order('id', 'ASC')
            ->fetch();
    }

    public function testRoutesRequireAuthentication()
    {
        $this->get('/api/live-handlers')->assertUnauthorized();
        $this->postJson('/api/live-handlers', [])->assertUnauthorized();
        $this->postJson('/api/live-handlers/1/runs', ['type' => 'pr.opened'])->assertUnauthorized();
    }

    public function testLifecycleKeepsEveryVersion()
    {
        $this->register();
        $created = $this->createHandler();
        $this->assertSame(1, $created['version']);
        $this->assertSame(['repository' => 'api'], $created['config']);
        $this->assertTrue($created['enabled']);

        $id = $created['id'];
        $updated = $this->putJson("/api/live-handlers/{$id}", ['source' => "print('v2')\n"])->assertOk()->json();
        $this->assertSame(2, $updated['version']);
        $this->assertSame('Pipelines', $updated['name'], 'the fields left out are kept');

        $paused = $this->putJson("/api/live-handlers/{$id}", ['enabled' => false])->assertOk()->json();
        $this->assertFalse($paused['enabled']);
        $this->assertSame(2, $paused['version'], 'pausing makes no version');

        $versions = $this->get("/api/live-handlers/{$id}/versions")->assertOk()->json();
        $this->assertSame([2, 1], array_column($versions, 'version'));
        $this->assertSame('user', $versions[0]['origin']);
        $this->assertSame(self::PYTHON, $this->get("/api/live-handlers/{$id}/versions/1")->assertOk()->json()['source']);

        $restored = $this->postJson("/api/live-handlers/{$id}/versions/1/restore")->assertOk()->json();
        $this->assertSame(3, $restored['version']);
        $this->assertSame(self::PYTHON, $restored['source']);

        $types = array_map(fn (History $line) => $line->type, History::select()->where('type', 'live_handler.%', 'LIKE')->order('id', 'ASC')->fetch());
        $this->assertSame(['live_handler.created', 'live_handler.updated', 'live_handler.disabled', 'live_handler.updated', 'live_handler.restored'], $types);

        $this->delete("/api/live-handlers/{$id}")->assertNoContent();
        $this->get("/api/live-handlers/{$id}")->assertNotFound();
        $this->get('/api/live-handlers/999/versions/1')->assertNotFound();
    }

    public function testValidation()
    {
        $this->register();
        $this->postJson('/api/live-handlers', ['name' => 'X', 'language' => 'ruby', 'source' => 'puts 1', 'listen' => ['*']])->assertUnprocessableContent();
        $this->postJson('/api/live-handlers', ['name' => 'X', 'language' => 'python', 'source' => 'print(1)', 'listen' => []])->assertUnprocessableContent();
        $this->postJson('/api/live-handlers', ['name' => 'X', 'language' => 'python', 'source' => 'print(1)', 'listen' => ['*'], 'config' => [1, 2]])->assertUnprocessableContent();

        $notJson = $this->postJson('/api/live-handlers', ['name' => 'X', 'language' => 'json', 'source' => '{"deploy.*": ', 'listen' => ['*']])->assertUnprocessableContent()->json();
        $this->assertStringContainsString('not valid JSON', $notJson['error']);
        $unknownKey = $this->postJson('/api/live-handlers', ['name' => 'X', 'language' => 'json', 'source' => '{"deploy.*": {"exec": "ls"}}', 'listen' => ['*']])->assertUnprocessableContent()->json();
        $this->assertStringContainsString('unknown keys exec', $unknownKey['error']);
        $openQuote = $this->postJson('/api/live-handlers', ['name' => 'X', 'language' => 'json', 'source' => '{"deploy.*": "echo \"open"}', 'listen' => ['*']])->assertUnprocessableContent()->json();
        $this->assertStringContainsString('quote left open', $openQuote['error']);
        $badNext = $this->postJson('/api/live-handlers', ['name' => 'X', 'language' => 'json', 'source' => '{"deploy.*": {"run": "true", "next": {"type": "Not A Type"}}}', 'listen' => ['*']])->assertUnprocessableContent()->json();
        $this->assertStringContainsString('next event', $badNext['error']);

        $valid = $this->createHandler(['language' => 'json', 'source' => '{"deploy.*": {"run": ["echo {payload.branch}"], "response": {"branch": "{stdout}"}, "next": {"type": "deploy.done"}}}']);
        $this->assertSame('json', $valid['language']);

        $python = $this->createHandler(['name' => 'Script']);
        $this->putJson("/api/live-handlers/{$python['id']}", ['language' => 'json'])->assertUnprocessableContent();
    }

    public function testHandlersArePersonal()
    {
        $this->register('alice@example.com');
        $handler = $this->createHandler();
        $workspace = SelectedWorkspace::get();
        $this->logOut();

        $bob = $this->register('bob@example.com');
        $this->logOut();
        $this->logIn('alice@example.com');
        $this->postJson("/api/workspaces/{$workspace}/members", ['email' => 'bob@example.com'])->assertOk();
        $this->logOut();
        $this->logIn('bob@example.com');
        $this->putJson('/api/workspaces/current', ['workspace' => $workspace])->assertOk();

        $this->assertSame([], $this->get('/api/live-handlers')->assertOk()->json());
        $this->get("/api/live-handlers/{$handler['id']}")->assertNotFound();
        $this->putJson("/api/live-handlers/{$handler['id']}", ['enabled' => false])->assertNotFound();
        $this->postJson("/api/live-handlers/{$handler['id']}/runs", ['type' => 'pr.opened'])->assertNotFound();

        $this->logOut();
        $this->logIn('alice@example.com');
        $this->delete("/api/workspaces/{$workspace}/members/{$bob}")->assertNoContent();
        $this->assertNotNull(LiveHandler::find($handler['id']), 'removing another member keeps the handlers of the user');
    }

    public function testEventRunsTheListeningHandlersInTheirOrder()
    {
        $this->register();
        $first = $this->createHandler(['name' => 'First']);
        $second = $this->createHandler(['name' => 'Second', 'listen' => ['pr.pipeline.*']]);
        $this->createHandler(['name' => 'Other events', 'listen' => ['task.*']]);
        $this->createHandler(['name' => 'Paused', 'enabled' => false]);
        $this->putJson('/api/live-handlers/order', ['handlers' => [$second['id'], $first['id'], $first['id'] + 2, $first['id'] + 3]])->assertOk();

        $this->trigger('pr.pipeline.failed', ['branch' => 'main']);
        $this->processQueue();

        $this->assertSame(['Second', 'First'], array_map(fn (array $call) => $call['event']['handler']['name'], $this->sandboxCalls));
        $call = $this->sandboxCalls[1];
        $this->assertSame('python', $call['language']);
        $this->assertSame(self::PYTHON, $call['source']);
        $this->assertMatchesRegularExpression('/^u\d+-w\d+$/', $call['pair']);
        $this->assertSame('pr.pipeline.failed', $call['event']['event']);
        $this->assertSame(['branch' => 'main'], $call['event']['payload']);
        $this->assertSame(['repository' => 'api'], $call['event']['config']);
        $this->assertFalse($call['event']['manual']);
        $this->assertStringStartsWith('tower_', $call['tower_token']);

        $this->assertSame(0, ApiToken::select()->where('live_handler', null, '<>')->count(), 'the token of a run dies with it');
        $this->assertSame([], $this->get('/api/tokens')->assertOk()->json());

        $runs = $this->get("/api/live-handlers/{$first['id']}/runs")->assertOk()->json();
        $this->assertCount(1, $runs);
        $this->assertSame('succeeded', $runs[0]['status']);
        $this->assertSame("pr.pipeline.failed\n", $runs[0]['output_preview']);
        $this->assertSame('succeeded', $this->get('/api/live-handlers')->assertOk()->json()[1]['last_run']['status']);

        $this->putJson('/api/live-handlers/order', ['handlers' => [$first['id']]])->assertUnprocessableContent();
    }

    public function testNextEventsAreTriggeredWithTheirGuards()
    {
        $this->register();
        $handler = $this->createHandler(['listen' => ['report.*', 'step.*']]);
        $this->sandboxAnswers[] = $this->succeeded('', [
            ['type' => 'report.ready', 'payload' => ['count' => 2]],
            ['type' => 'report.asked'],
            ['type' => 'Not a type'],
        ]);

        $this->trigger('report.asked');
        $queue = inject(LiveHandlerQueue::class);
        $queue->processNext();

        $lines = $this->handlerEvents();
        $this->assertCount(1, $lines, 'the same type and an invalid type are ignored');
        $details = json_decode($lines[0]->details, true);
        $this->assertSame('report.ready', $details['event']);
        $this->assertSame(['count' => 2], $details['payload']);
        $this->assertSame('Pipelines', $details['handler']);

        $this->processQueue();
        $this->sandboxAnswers = array_fill(0, 20, fn (array $body) => $this->succeeded('', [['type' => 'step.'.((int) substr($body['event']['event'], 5) + 1)]]));
        $this->trigger('step.0');
        $this->processQueue();
        $steps = array_filter($this->handlerEvents(), fn (History $line) => str_starts_with(json_decode($line->details, true)['event'], 'step.'));
        $this->assertCount(EventService::MAX_LIVE_HANDLER_CHAIN, $steps);

        $runs = $this->get("/api/live-handlers/{$handler['id']}/runs")->assertOk()->json();
        $this->assertSame(array_slice($runs, 2), $this->get("/api/live-handlers/{$handler['id']}/runs?status=succeeded&before={$runs[1]['id']}")->assertOk()->json());
    }

    public function testOnlyABeaconEmittingToTheWorkspaceRunsTheHandlers()
    {
        $this->register();
        $this->createHandler(['listen' => ['probe.*']]);
        $webhooks = [['name' => 'Probe', 'events' => ['probe.hit']]];
        $closed = $this->postJson('/api/beacons', ['name' => 'Closed', 'hours' => 1, 'webhooks' => $webhooks])->assertCreated()->json();
        $emitting = $this->postJson('/api/beacons', ['name' => 'Emitting', 'hours' => 1, 'webhooks' => $webhooks, 'emit_to_workspace' => true])->assertCreated()->json();

        foreach ([$closed, $emitting] as $beacon) {
            $webhook = $beacon['webhooks'][0];
            $this->assertResponseOf(new Request('POST', $webhook['path'], [], [], ['content-type' => 'application/json', 'X-Tower-Secret' => $webhook['secret']], body: '{"from":"'.$beacon['beacon']['name'].'"}'))->assertNoContent();
        }
        $this->processQueue();

        $this->assertSame([['from' => 'Emitting']], array_map(fn (array $call) => $call['event']['payload'], $this->sandboxCalls));
    }

    public function testManualRunReportsWithoutSending()
    {
        $this->register();
        $handler = $this->createHandler(['enabled' => false]);
        $this->sandboxAnswers[] = $this->succeeded('done', [['type' => 'report.ready']]);

        $run = $this->postJson("/api/live-handlers/{$handler['id']}/runs", ['type' => 'task.created', 'payload' => ['title' => 'Fix']])->assertCreated()->json();
        $this->assertTrue($run['manual']);
        $this->assertSame('done', $run['output']);
        $this->assertSame([['type' => 'report.ready']], $run['next']);
        $this->assertSame([], $this->handlerEvents(), 'the next events of a manual run are only reported');
        $this->assertSame(['title' => 'Fix'], $this->sandboxCalls[0]['event']['payload']);
        $this->assertTrue($this->sandboxCalls[0]['event']['manual']);
        $this->assertSame($run, $this->get("/api/live-handlers/{$handler['id']}/runs/{$run['id']}")->assertOk()->json());

        $this->sandboxAnswers[] = Response::json(['error' => 'pair "u1-w1" already has a run in progress'], 429);
        $this->postJson("/api/live-handlers/{$handler['id']}/runs", ['type' => 'task.created'])->assertConflict();

        $this->sandboxAnswers[] = Response::json(['status' => 'timeout', 'exit_code' => 137, 'stdout' => '', 'stderr' => '', 'truncated' => false, 'duration_ms' => 60000, 'next' => []]);
        $this->assertSame('timeout', $this->postJson("/api/live-handlers/{$handler['id']}/runs", ['type' => 'task.created'])->assertCreated()->json()['status']);
    }

    public function testABusySandboxRetriesOnlyTheHandlersThatDidNotRun()
    {
        $this->register();
        $this->createHandler(['name' => 'First']);
        $this->createHandler(['name' => 'Second']);
        $this->sandboxAnswers[] = $this->succeeded();
        $this->sandboxAnswers[] = Response::json(['error' => 'pair "u1-w1" already has a run in progress'], 429);

        $this->trigger('pr.opened');
        $queue = inject(LiveHandlerQueue::class);
        $queue->processNext();
        $this->assertFalse($queue->processNext(), 'the retry waits without holding the worker');

        usleep(LiveHandlerQueue::BUSY_RETRY_SECONDS * 1_000_000 + 100_000);
        $this->processQueue();

        $this->assertSame(['First', 'Second', 'Second'], array_map(fn (array $call) => $call['event']['handler']['name'], $this->sandboxCalls));
        $this->assertSame(['succeeded', 'succeeded'], array_map(fn (LiveHandlerRun $run) => $run->status, LiveHandlerRun::select()->order('id', 'ASC')->fetch()));
    }

    public function testTheLastAttemptRecordsTheSandboxAsUnavailable()
    {
        $this->register();
        $this->createHandler();
        $this->trigger('pr.opened');
        inject(LiveHandlerQueue::class)->flush();
        $line = History::findWhere(['type' => EventService::HISTORY_TYPE]);
        $this->sandboxAnswers[] = Response::json(['error' => 'every slot is taken'], 503);

        inject(LiveHandlerRunner::class)->deliver($line->workspace, $line->id, 'pr.opened', '{}', giveUpWhenBusy: true);

        $this->assertSame('unavailable', LiveHandlerRun::findWhere(['history' => $line->id])->status);
    }

    public function testNothingRunsWithoutSandbox()
    {
        $this->register();
        $handler = $this->createHandler();
        $this->assertSame(['enabled' => true], $this->get('/api/live-handlers/sandbox')->assertOk()->json());
        Configuration::getInstance()->add(new SandboxConfiguration());
        $this->assertSame(['enabled' => false], $this->get('/api/live-handlers/sandbox')->assertOk()->json());

        $this->trigger('pr.opened');
        $this->processQueue();
        $this->assertSame([], $this->sandboxCalls);

        $run = $this->postJson("/api/live-handlers/{$handler['id']}/runs", ['type' => 'pr.opened'])->assertCreated()->json();
        $this->assertSame('unavailable', $run['status']);
        $this->assertStringContainsString('SANDBOX_TOKEN', $run['errors']);
    }

    public function testRemovedMemberLosesTheirHandlers()
    {
        $this->register('alice@example.com');
        $workspace = SelectedWorkspace::get();
        $this->logOut();
        $bob = $this->register('bob@example.com');
        $this->logOut();
        $this->logIn('alice@example.com');
        $this->postJson("/api/workspaces/{$workspace}/members", ['email' => 'bob@example.com'])->assertOk();
        $this->logOut();
        $this->logIn('bob@example.com');
        $this->putJson('/api/workspaces/current', ['workspace' => $workspace])->assertOk();
        $handler = $this->createHandler();
        $this->postJson("/api/live-handlers/{$handler['id']}/runs", ['type' => 'pr.opened'])->assertCreated();
        $this->logOut();

        $this->logIn('alice@example.com');
        $this->delete("/api/workspaces/{$workspace}/members/{$bob}")->assertNoContent();
        $this->assertNull(LiveHandler::find($handler['id']));
    }

    public function testAnAgentWritesAVersionOfOriginMcp()
    {
        $this->register();
        $workspace = Workspace::find(SelectedWorkspace::get());
        $workspace->mcp_access = 'write';
        $workspace->save();
        $token = $this->postJson('/api/tokens', ['name' => 'Claude Code', 'scope' => 'write'])->assertCreated()->json()['value'];
        Authentication::getInstance()->logout();
        SelectedWorkspace::unset();

        $call = fn (string $tool, array $arguments) => $this->assertResponseOf(new Request('POST', '/mcp', [], [], [
            'content-type' => 'application/json',
            'accept' => 'application/json, text/event-stream',
            'mcp-protocol-version' => '2025-11-25',
            'authorization' => "Bearer {$token}",
        ], body: json_encode(['jsonrpc' => '2.0', 'id' => 1, 'method' => 'tools/call', 'params' => ['name' => $tool, 'arguments' => (object) $arguments]])))->assertOk()->json()['result'];

        $created = $call('create_live_handler', ['name' => 'Agent', 'language' => 'python', 'source' => 'print(1)', 'listen' => ['*']]);
        $this->assertFalse($created['isError'] ?? false, json_encode($created));
        $handler = json_decode($created['content'][0]['text'], true);

        $versions = json_decode($call('list_live_handler_versions', ['handler' => $handler['id']])['content'][0]['text'], true);
        $this->assertSame('mcp', $versions[0]['origin']);
    }
}
