<?php

namespace Tests\Integration;

use App\Domain\Beacon\BeaconService;
use App\Domain\History\HistoryConfiguration;
use App\Domain\History\HistoryService;
use App\Domain\Workspace\WorkspaceSignals;
use App\Models\AccessKey;
use App\Models\Beacon;
use App\Models\History;
use App\Models\Webhook;
use App\Session\SelectedWorkspace;
use Cube\Security\Authentication;
use Cube\Test\CubeTestCase;
use Cube\Web\Http\Request;
use Cube\Web\Websocket\Broadcast\Broadcast;
use Cube\Web\Websocket\Broadcast\BroadcastConfiguration;

class BeaconTest extends CubeTestCase
{
    private Broadcast $originalBroadcast;
    private object $broadcast;

    protected function setUp(): void
    {
        parent::setUp();
        Authentication::getInstance()->logout();
        SelectedWorkspace::unset();

        $this->originalBroadcast = Broadcast::getInstance();
        $this->broadcast = new class(new BroadcastConfiguration()) extends Broadcast {
            public array $emitted = [];

            public function emit(string $event, array $data): bool
            {
                if (!in_array($data['type'] ?? null, WorkspaceSignals::SIGNALS, true))
                    $this->emitted[] = $data;

                return true;
            }
        };
        Broadcast::setInstance($this->broadcast);

        $this->postJson('/api/auth/register', ['email' => 'alice@example.com', 'password' => 'correct horse battery'])->assertCreated();
    }

    protected function tearDown(): void
    {
        Broadcast::setInstance($this->originalBroadcast);
        parent::tearDown();
    }

    private function beacon(string $name = 'Laravel probe', int $hours = 2): array
    {
        return $this->postJson('/api/beacons', ['name' => $name, 'hours' => $hours, 'webhooks' => [['name' => 'Probe', 'events' => ['probe.hit']]]])->assertCreated()->json();
    }

    private function call(array $created, string $body = '{"route":"/invoices"}')
    {
        $webhook = $created['webhooks'][0];

        return $this->assertResponseOf(new Request('POST', $webhook['path'], [], [], ['content-type' => 'application/json', 'X-Tower-Secret' => $webhook['secret']], body: $body));
    }

    public function testCreationGivesTheSecretsAndStaysOutOfTheWorkspaceScreens()
    {
        $created = $this->beacon();

        $this->assertSame('Laravel probe', $created['beacon']['name']);
        $this->assertTrue($created['beacon']['active']);
        $this->assertStringStartsWith('/api/hooks/', $created['webhooks'][0]['path']);
        $this->assertStringStartsWith('whsec_', $created['webhooks'][0]['secret']);
        $this->assertStringStartsWith('twr_', $created['config']['client_id']);
        $this->assertArrayNotHasKey('handlers', $created['config']);

        $this->assertSame([], $this->get('/api/webhooks')->assertOk()->json());
        $this->assertSame([], $this->get('/api/access-keys')->assertOk()->json());
        $webhook = Webhook::findWhere(['beacon' => $created['beacon']['id']]);
        $this->putJson("/api/webhooks/{$webhook->id}", ['name' => 'Taken', 'events' => ['a.b'], 'enabled' => true])->assertNotFound();
        $key = AccessKey::findWhere(['beacon' => $created['beacon']['id']]);
        $this->delete("/api/access-keys/{$key->id}")->assertNotFound();
    }

    public function testInvalidBeaconsAreRefused()
    {
        $webhooks = [['name' => 'Probe', 'events' => ['probe.hit']]];
        $this->postJson('/api/beacons', ['name' => 'Probe', 'hours' => 0, 'webhooks' => $webhooks])->assertUnprocessableContent();
        $this->postJson('/api/beacons', ['name' => 'Probe', 'hours' => 169, 'webhooks' => $webhooks])->assertUnprocessableContent();
        $this->postJson('/api/beacons', ['name' => 'Probe', 'hours' => 1, 'webhooks' => []])->assertUnprocessableContent();
        $this->postJson('/api/beacons', ['name' => 'Probe', 'hours' => 1, 'webhooks' => [['name' => 'Probe', 'events' => ['Not A Type']]]])->assertUnprocessableContent();
        $this->postJson('/api/beacons', ['name' => '', 'hours' => 1, 'webhooks' => $webhooks])->assertUnprocessableContent();
    }

    public function testABeaconOpensToTheWorkspaceEachWayOnItsOwn()
    {
        $closed = $this->beacon();
        $this->assertNull($closed['beacon']['receive_workspace']);
        $this->assertFalse($closed['beacon']['emit_to_workspace']);

        $webhooks = [['name' => 'Probe', 'events' => ['probe.hit']]];
        $this->postJson('/api/beacons', ['name' => 'Probe', 'hours' => 1, 'webhooks' => $webhooks, 'receive_workspace' => []])->assertUnprocessableContent();
        $this->postJson('/api/beacons', ['name' => 'Probe', 'hours' => 1, 'webhooks' => $webhooks, 'receive_workspace' => ['Not A Pattern']])->assertUnprocessableContent();

        $open = $this->postJson('/api/beacons', ['name' => 'Open', 'hours' => 1, 'webhooks' => $webhooks, 'receive_workspace' => ['test.b', 'test.b', 'pr.*'], 'emit_to_workspace' => true])->assertCreated()->json();
        $this->assertSame(['test.b', 'pr.*'], $open['beacon']['receive_workspace']);
        $this->assertTrue($open['beacon']['emit_to_workspace']);
        $this->assertSame($open['beacon']['receive_workspace'], $this->get('/api/beacons')->assertOk()->json()[0]['receive_workspace']);

        $details = json_decode(History::find($open['beacon']['history'])->details, true);
        $this->assertSame(['test.b', 'pr.*'], $details['receive_workspace']);
        $this->assertTrue($details['emit_to_workspace']);
    }

    public function testCallsAreListedUnderTheBeaconLine()
    {
        $created = $this->beacon();
        $this->call($created)->assertNoContent();

        $lines = $this->get('/api/history')->assertOk()->json();
        $this->assertSame(['beacon.created'], array_column($lines, 'type'));
        $this->assertSame(1, $lines[0]['children']);
        $this->assertSame($created['beacon']['history'], $lines[0]['id']);

        $children = $this->get('/api/history?parent='.$created['beacon']['history'])->assertOk()->json();
        $this->assertSame(['event.triggered'], array_column($children, 'type'));
        $this->assertSame($created['beacon']['history'], $children[0]['parent']);
        $this->assertSame('/invoices', json_decode($children[0]['details'], true)['payload']['route']);

        $event = array_values(array_filter($this->broadcast->emitted, fn (array $data) => 'event' === ($data['type'] ?? null)))[0];
        $this->assertSame('probe.hit', $event['event']);
        $this->assertSame($created['beacon']['id'], $event['beacon']);

        $this->assertSame([], $this->get('/api/history/events')->assertOk()->json());
        $this->assertSame(1, $this->get('/api/beacons')->assertOk()->json()[0]['events']);
    }

    public function testAWorkspaceHasFiveActiveBeaconsAtMost()
    {
        $created = array_map(fn (int $index) => $this->beacon("Probe {$index}"), range(1, BeaconService::MAX_ACTIVE));
        $this->postJson('/api/beacons', ['name' => 'One more', 'hours' => 1, 'webhooks' => [['name' => 'Probe', 'events' => ['probe.hit']]]])->assertConflict();

        $this->postJson("/api/beacons/{$created[0]['beacon']['id']}/expire", [])->assertOk();
        $this->beacon('One more');
    }

    public function testExpiringRevokesTheConfigurationAndRefusesTheCalls()
    {
        $created = $this->beacon();

        $expired = $this->postJson("/api/beacons/{$created['beacon']['id']}/expire", [])->assertOk()->json();
        $this->assertFalse($expired['active']);
        $this->assertNotNull($expired['expired_at']);
        $this->postJson("/api/beacons/{$created['beacon']['id']}/expire", [])->assertConflict();
        $this->postJson('/api/beacons/999/expire', [])->assertNotFound();

        $this->call($created)->assertGone();
        $this->assertNotNull(AccessKey::findWhere(['beacon' => $created['beacon']['id']])->revoked_at);
        $this->assertContains(['type' => 'disconnect', 'workspace' => null, 'access_key' => AccessKey::findWhere(['beacon' => $created['beacon']['id']])->id, 'reason' => 'revoked'], array_map(
            fn (array $data) => ['type' => $data['type'] ?? null, 'workspace' => $data['workspace'] ?? null, 'access_key' => $data['access_key'] ?? null, 'reason' => $data['reason'] ?? null],
            $this->broadcast->emitted
        ));

        $children = $this->get('/api/history?parent='.$created['beacon']['history'])->assertOk()->json();
        $this->assertSame(['beacon.expired'], array_column($children, 'type'));
        $this->assertTrue(json_decode($children[0]['details'], true)['manual']);
    }

    public function testBeaconsExpireAtTheirTime()
    {
        $created = $this->beacon();
        Beacon::update()->set('expires_at', date('Y-m-d H:i:s', strtotime('-1 minute')))->where('id', $created['beacon']['id'])->fetch();

        // Between its time and the next run of the schedule, the calls are already refused
        $this->call($created)->assertGone();

        inject(BeaconService::class)->expireDue();

        $this->assertNotNull(Beacon::find($created['beacon']['id'])->expired_at);
        $this->assertFalse(json_decode(History::findWhere(['type' => 'beacon.expired'])->details, true)['manual']);
    }

    public function testCallsAreThrottled()
    {
        $created = $this->beacon();
        foreach (range(1, 60) as $_)
            $this->call($created)->assertNoContent();

        $this->call($created)->assertTooManyRequests();
    }

    public function testPurgeDeletesOldBeaconsWithTheirLines()
    {
        $old = $this->beacon('Old');
        $kept = $this->beacon('Kept');
        $this->call($old)->assertNoContent();
        $this->postJson("/api/beacons/{$old['beacon']['id']}/expire", [])->assertOk();
        Beacon::update()->set('created_at', date('Y-m-d H:i:s', strtotime('-40 days')))->where('id', $old['beacon']['id'])->fetch();
        History::update()->set('created_at', date('Y-m-d H:i:s', strtotime('-40 days')))->where('id', $old['beacon']['history'])->fetch();

        inject(BeaconService::class)->purgeExpired(new HistoryConfiguration());

        $this->assertNull(Beacon::find($old['beacon']['id']));
        $this->assertNull(History::find($old['beacon']['history']));
        $this->assertSame(0, History::select()->where('parent', $old['beacon']['history'])->count());
        $this->assertNull(Webhook::findWhere(['beacon' => $old['beacon']['id']]));
        $this->assertNull(AccessKey::findWhere(['beacon' => $old['beacon']['id']]));
        $this->assertNotNull(Beacon::find($kept['beacon']['id']));
    }

    public function testHistoryPurgeTakesTheChildrenOfAnExpiredLine()
    {
        $created = $this->beacon();
        $this->call($created)->assertNoContent();
        History::update()->set('created_at', date('Y-m-d H:i:s', strtotime('-40 days')))->where('id', $created['beacon']['history'])->fetch();

        inject(HistoryService::class)->purgeExpired(new HistoryConfiguration());

        $this->assertSame(0, History::select()->count());
        inject(BeaconService::class)->purgeExpired(new HistoryConfiguration());
    }

    public function testBeaconsStayInTheirWorkspace()
    {
        $created = $this->beacon();

        Authentication::getInstance()->logout();
        SelectedWorkspace::unset();
        $this->postJson('/api/auth/register', ['email' => 'bob@example.com', 'password' => 'correct horse battery'])->assertCreated();

        $this->assertSame([], $this->get('/api/beacons')->assertOk()->json());
        $this->postJson("/api/beacons/{$created['beacon']['id']}/expire", [])->assertNotFound();
        $this->assertSame([], $this->get('/api/history?parent='.$created['beacon']['history'])->assertOk()->json());
    }
}
