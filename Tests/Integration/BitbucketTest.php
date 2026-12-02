<?php

namespace Tests\Integration;

use App\Domain\Integrations\Bitbucket\BitbucketClient;
use App\Domain\Integrations\Bitbucket\BitbucketProvider;
use App\Domain\Integrations\IntegrationConfiguration;
use App\Domain\Integrations\IntegrationEvents;
use App\Domain\Integrations\IntegrationService;
use App\Domain\Integrations\PullRequestComment;
use App\Domain\Integrations\PullRequestContent;
use App\Domain\Integrations\PullRequestData;
use App\Domain\Integrations\PullRequestProvider;
use App\Domain\Integrations\PullRequestRefusal;
use App\Domain\Integrations\PullRequestSync;
use App\Domain\Workspace\WorkspaceSignals;
use App\Models\Integration;
use App\Models\PullRequest;
use App\Session\SelectedWorkspace;
use Cube\Security\Authentication;
use Cube\Test\CubeTestCase;
use Cube\Web\Http\HttpMockServer;
use Cube\Web\Http\MockServers;
use Cube\Web\Http\Response;
use Cube\Web\Router\Route;
use Cube\Web\Websocket\Broadcast\Broadcast;
use Cube\Web\Websocket\Broadcast\BroadcastConfiguration;

class BitbucketTest extends CubeTestCase
{
    private Broadcast $originalBroadcast;
    private object $broadcast;

    protected function setUp(): void
    {
        parent::setUp();
        Authentication::getInstance()->logout();
        SelectedWorkspace::unset();

        // Never reach the real websocket server
        $this->originalBroadcast = Broadcast::getInstance();
        $this->broadcast = new class(new BroadcastConfiguration()) extends Broadcast {
            public array $emitted = [];

            public array $signals = [];

            public function emit(string $event, array $data): bool
            {
                // Signals to the browsers are kept apart from what the devices receive
                if (in_array($data['type'] ?? null, WorkspaceSignals::SIGNALS, true)) {
                    $this->signals[] = $data;
                    return true;
                }

                $this->emitted[] = $data;

                return true;
            }
        };
        Broadcast::setInstance($this->broadcast);
    }

    protected function tearDown(): void
    {
        Broadcast::setInstance($this->originalBroadcast);
        parent::tearDown();
    }

    private function register(string $email = 'alice@example.com'): void
    {
        $this->postJson('/api/auth/register', ['email' => $email, 'password' => 'correct horse battery'])->assertCreated();
    }

    private function save(array $override = []): array
    {
        return $this->putJson('/api/integrations/bitbucket', [
            'workspace' => 'team',
            'email' => 'me@example.com',
            'token' => 'the-api-token',
            ...$override,
        ])->assertOk()->json();
    }

    private function integration(): Integration
    {
        return Integration::findWhere(['type' => IntegrationService::TYPE_BITBUCKET]);
    }

    private function pr(string $id = '1', array $override = []): PullRequestData
    {
        return new PullRequestData(...[
            'externalId' => $id,
            'repository' => 'team/api',
            'title' => "PR {$id}",
            'author' => 'Alice',
            'state' => PullRequestData::STATE_OPEN,
            'draft' => false,
            'sourceBranch' => "feature-{$id}",
            'targetBranch' => 'main',
            'sourceCommit' => 'abc',
            'url' => "https://bitbucket.org/team/api/pull-requests/{$id}",
            'commentCount' => 0,
            'reviewers' => [],
            ...$override,
        ]);
    }

    private function fakeForge(): object
    {
        return new class implements PullRequestProvider {
            public array $open = [];
            public array $final = [];
            public string $pipeline = PullRequestData::PIPELINE_SUCCESS;
            public int $pipelineCalls = 0;
            public ?\Throwable $failure = null;

            public function openPullRequests(): array
            {
                if ($this->failure)
                    throw $this->failure;

                return $this->open;
            }

            public function pullRequest(string $repository, string $externalId): ?PullRequestData
            {
                return $this->final[$externalId] ?? null;
            }

            public function pullRequestContent(string $repository, string $externalId): ?PullRequestContent
            {
                return null;
            }

            public function searchPullRequests(string $repository, ?string $branch, string $state, int $limit): ?array
            {
                return null;
            }

            public function pullRequestDiff(string $repository, string $externalId): ?string
            {
                return null;
            }

            public function createPullRequest(string $repository, string $title, string $sourceBranch, ?string $targetBranch, string $description, bool $draft): PullRequestContent|PullRequestRefusal
            {
                return PullRequestRefusal::notFound();
            }

            public function markPullRequestReady(string $repository, string $externalId): PullRequestData|PullRequestRefusal
            {
                return PullRequestRefusal::notFound();
            }

            public function commentPullRequest(string $repository, string $externalId, string $body, ?string $parent, ?string $path, ?int $line): PullRequestComment|PullRequestRefusal
            {
                return PullRequestRefusal::notFound();
            }

            public function resolveThread(string $repository, string $externalId, string $comment, bool $resolved): ?PullRequestRefusal
            {
                return PullRequestRefusal::notFound();
            }

            public function pipelineStatus(string $repository, string $externalId): string
            {
                ++$this->pipelineCalls;

                return $this->pipeline;
            }
        };
    }

    private function sync(object $forge): void
    {
        $sync = new class(new IntegrationService(), inject(IntegrationEvents::class), $forge) extends PullRequestSync {
            public function __construct(IntegrationService $integrations, IntegrationEvents $events, private object $forge)
            {
                parent::__construct($integrations, $events);
            }

            protected function provider(Integration $integration): PullRequestProvider
            {
                return $this->forge;
            }
        };

        $sync->sync($this->integration());
    }

    private function historyTypes(): array
    {
        return array_column($this->get('/api/history')->assertOk()->json(), 'type');
    }

    /**
     * @return array<string,array> The details of the newest line of each type
     */
    private function historyDetails(): array
    {
        $details = [];
        foreach (array_reverse($this->get('/api/history')->assertOk()->json()) as $line)
            $details[$line['type']] = json_decode($line['details'], true);

        return $details;
    }

    public function testTokenIsEncryptedAndNeverGivenBack()
    {
        $this->register();
        $body = $this->save();

        $this->assertStringNotContainsString('the-api-token', json_encode($body));
        $this->assertStringNotContainsString('the-api-token', $this->integration()->credentials);

        $credentials = $this->integration()->credentials;
        $this->putJson('/api/integrations/bitbucket', ['workspace' => 'team', 'email' => 'other@example.com'])->assertOk();
        $this->assertSame($credentials, $this->integration()->credentials);
    }

    public function testNewIntegrationNeedsAToken()
    {
        $this->register();

        $this->putJson('/api/integrations/bitbucket', ['workspace' => 'team', 'email' => 'me@example.com'])->assertUnprocessableContent();
        $this->putJson('/api/integrations/bitbucket', ['workspace' => '../evil', 'email' => 'me@example.com', 'token' => 'x'])->assertUnprocessableContent();
    }

    public function testFirstSyncIsTheReferenceThenDifferencesAreLogged()
    {
        $this->register();
        $this->save();
        $forge = $this->fakeForge();
        $forge->open = [$this->pr('1')];

        $this->sync($forge);
        $this->assertSame(1, PullRequest::select()->where('integration', $this->integration()->id)->count());
        $this->assertSame([], $this->historyTypes());

        $forge->open = [$this->pr('1', ['commentCount' => 2]), $this->pr('2')];
        $this->sync($forge);
        $this->assertEqualsCanonicalizing(['pr.opened', 'pr.commented'], $this->historyTypes());

        $forge->open = [$this->pr('2')];
        $forge->final = ['1' => $this->pr('1', ['state' => PullRequestData::STATE_MERGED])];
        $this->sync($forge);

        $this->assertSame(PullRequestData::STATE_MERGED, PullRequest::findWhere(['external_id' => '1'])->state);
        $this->assertSame('pr.merged', $this->historyTypes()[0]);

        $forge->open = [];
        $forge->final = ['2' => $this->pr('2', ['state' => PullRequestData::STATE_DECLINED])];
        $this->sync($forge);
        $this->assertSame('pr.declined', $this->historyTypes()[0]);
        $this->assertSame('declined', $this->historyDetails()['pr.declined']['state']);
    }

    public function testEachChangeIsAPreciseEventSentToTheDevices()
    {
        $this->register();
        $this->save();
        $forge = $this->fakeForge();
        $forge->open = [$this->pr('1', ['draft' => true, 'reviewers' => ['u1' => ['name' => 'Bob', 'status' => PullRequestData::REVIEW_PENDING]]])];
        $this->sync($forge);

        $forge->pipeline = PullRequestData::PIPELINE_FAILED;
        $forge->open = [$this->pr('1', [
            'title' => 'Renamed',
            'draft' => false,
            'sourceCommit' => 'def',
            'targetBranch' => 'develop',
            'commentCount' => 3,
            'reviewers' => [
                'u1' => ['name' => 'Bob', 'status' => PullRequestData::REVIEW_APPROVED],
                'u2' => ['name' => 'Carol', 'status' => PullRequestData::REVIEW_CHANGES_REQUESTED],
            ],
        ])];
        $this->sync($forge);

        $this->assertEqualsCanonicalizing([
            'pr.ready', 'pr.pushed', 'pr.retargeted', 'pr.commented', 'pr.review.approved', 'pr.review.changes_requested', 'pr.pipeline.failed',
        ], $this->historyTypes());

        $details = $this->historyDetails();
        $this->assertSame(['source' => 'bitbucket', 'id' => '1', 'repository' => 'team/api', 'title' => 'Renamed', 'url' => 'https://bitbucket.org/team/api/pull-requests/1', 'count' => 3, 'from' => 0, 'to' => 3], $details['pr.commented']);
        $this->assertSame(['success', 'failed'], [$details['pr.pipeline.failed']['from'], $details['pr.pipeline.failed']['to']]);
        $this->assertSame(['main', 'develop'], [$details['pr.retargeted']['from'], $details['pr.retargeted']['to']]);
        $this->assertSame('Bob', $details['pr.review.approved']['reviewer']);
        $this->assertSame('Carol', $details['pr.review.changes_requested']['reviewer']);

        $this->assertEqualsCanonicalizing($this->historyTypes(), array_column($this->broadcast->emitted, 'event'));

        $forge->pipeline = PullRequestData::PIPELINE_SUCCESS;
        $forge->open = [$this->pr('1', ['title' => 'Renamed again', 'sourceCommit' => 'ghi', 'targetBranch' => 'develop', 'commentCount' => 3, 'reviewers' => [
            'u1' => ['name' => 'Bob', 'status' => PullRequestData::REVIEW_APPROVED],
            'u2' => ['name' => 'Carol', 'status' => PullRequestData::REVIEW_CHANGES_REQUESTED],
        ]])];
        $this->sync($forge);
        $this->assertEqualsCanonicalizing(['pr.pushed', 'pr.pipeline.succeeded'], array_slice($this->historyTypes(), 0, 2));
        $this->assertCount(9, $this->historyTypes());
    }

    public function testPipelineIsOnlyAskedWhenItCanHaveChanged()
    {
        $this->register();
        $this->save();
        $forge = $this->fakeForge();
        $forge->open = [$this->pr('1')];

        $this->sync($forge);
        $this->sync($forge);
        $this->assertSame(1, $forge->pipelineCalls);

        $forge->open = [$this->pr('1', ['sourceCommit' => 'def'])];
        $forge->pipeline = PullRequestData::PIPELINE_RUNNING;
        $this->sync($forge);
        $this->sync($forge);
        $this->assertSame(3, $forge->pipelineCalls);
    }

    public function testFailureKeepsTheStoredStateAndReportsTheError()
    {
        $this->register();
        $this->save();
        $forge = $this->fakeForge();
        $forge->open = [$this->pr('1')];
        $this->sync($forge);

        $forge->failure = new \RuntimeException('Bitbucket answered 401');
        $this->sync($forge);

        $this->assertSame('Bitbucket answered 401', $this->integration()->last_error);
        $this->assertSame(1, PullRequest::select()->where('integration', $this->integration()->id)->count());
    }

    public function testReviewersAndWorkspaceIsolation()
    {
        $this->register();
        $this->save();
        $forge = $this->fakeForge();
        $forge->open = [$this->pr('1', ['reviewers' => [
            'u1' => ['name' => 'Bob', 'status' => PullRequestData::REVIEW_APPROVED],
            'u2' => ['name' => 'Carol', 'status' => PullRequestData::REVIEW_PENDING],
        ]])];
        $this->sync($forge);

        $approvals = $this->get('/api/pull-requests/approvals')->assertOk()->json();
        $this->assertEqualsCanonicalizing(['approved', 'pending'], array_column($approvals, 'status'));
        $this->assertCount(1, $this->get('/api/pull-requests')->assertOk()->json());

        Authentication::getInstance()->logout();
        SelectedWorkspace::unset();
        $this->register('bob@example.com');

        $this->assertSame([], $this->get('/api/pull-requests')->assertOk()->json());
        $this->assertSame([], $this->get('/api/pull-requests/approvals')->assertOk()->json());
        $this->get('/api/integrations/bitbucket')->assertNotFound();
    }

    public function testAnotherAccountStartsFromANewReference()
    {
        $this->register();
        $this->save();
        $forge = $this->fakeForge();
        $forge->open = [$this->pr('1')];
        $this->sync($forge);

        $this->putJson('/api/integrations/bitbucket', ['workspace' => 'other', 'email' => 'me@example.com'])->assertOk();
        $this->assertSame([], $this->get('/api/pull-requests')->assertOk()->json());

        $forge->open = [$this->pr('2')];
        $this->sync($forge);
        $this->assertSame([], $this->historyTypes());
    }

    public function testClosedPullRequestsArePurgedAfterTheRetention()
    {
        $this->register();
        $this->save();
        $forge = $this->fakeForge();
        $forge->open = [$this->pr('1'), $this->pr('2')];
        $this->sync($forge);
        $forge->open = [$this->pr('2')];
        $forge->final = ['1' => $this->pr('1', ['state' => PullRequestData::STATE_MERGED])];
        $this->sync($forge);

        $old = date('Y-m-d H:i:s', strtotime('-40 days'));
        foreach (['1', '2'] as $id) {
            $row = PullRequest::findWhere(['external_id' => $id]);
            $row->synced_at = $old;
            $row->save();
        }

        (new IntegrationService())->purgeClosedPullRequests(new IntegrationConfiguration());

        $this->assertNull(PullRequest::findWhere(['external_id' => '1']));
        $this->assertNotNull(PullRequest::findWhere(['external_id' => '2'])); // Still open
    }

    public function testBitbucketAnswersAreTranslated()
    {
        $client = new BitbucketClient('me@example.com', 'token');
        $client->setMockServer(HttpMockServer::fromArray([
            '/user' => Response::json(['uuid' => '{me}']),
            '/workspaces/team/pullrequests/%7Bme%7D' => Response::json(['values' => [[
                'id' => 7,
                'title' => 'Add login',
                'state' => 'OPEN',
                'draft' => true,
                'comment_count' => 3,
                'author' => ['display_name' => 'Alice'],
                'source' => ['branch' => ['name' => 'login'], 'commit' => ['hash' => 'abc123']],
                'destination' => ['branch' => ['name' => 'main'], 'repository' => ['full_name' => 'team/api']],
                'links' => ['html' => ['href' => 'https://bitbucket.org/team/api/pull-requests/7']],
                'participants' => [
                    ['role' => 'REVIEWER', 'approved' => true, 'state' => 'approved', 'user' => ['account_id' => 'u1', 'display_name' => 'Bob']],
                    ['role' => 'REVIEWER', 'approved' => false, 'state' => 'changes_requested', 'user' => ['account_id' => 'u2', 'display_name' => 'Carol']],
                    ['role' => 'REVIEWER', 'approved' => false, 'state' => null, 'user' => ['account_id' => 'u3', 'display_name' => 'Dan']],
                    ['role' => 'PARTICIPANT', 'approved' => false, 'state' => null, 'user' => ['account_id' => 'u4', 'display_name' => 'Eve']],
                ],
            ]]]),
            '/repositories/team/api/pullrequests/7/statuses' => Response::json(['values' => [['state' => 'SUCCESSFUL'], ['state' => 'INPROGRESS']]]),
            '/repositories/team/api/pullrequests/8/statuses' => Response::json(['values' => [['state' => 'SUCCESSFUL'], ['state' => 'FAILED']]]),
            '/repositories/team/api/pullrequests/9/statuses' => Response::json(['values' => []]),
        ]));
        $provider = new BitbucketProvider($client, 'team');

        $pullRequest = $provider->openPullRequests()[0];
        $this->assertSame('7', $pullRequest->externalId);
        $this->assertSame('team/api', $pullRequest->repository);
        $this->assertSame(PullRequestData::STATE_OPEN, $pullRequest->state);
        $this->assertTrue($pullRequest->draft);
        $this->assertSame('login', $pullRequest->sourceBranch);
        $this->assertSame('main', $pullRequest->targetBranch);
        $this->assertSame(3, $pullRequest->commentCount);
        $this->assertSame([
            'u1' => ['name' => 'Bob', 'status' => 'approved'],
            'u2' => ['name' => 'Carol', 'status' => 'changes_requested'],
            'u3' => ['name' => 'Dan', 'status' => 'pending'],
        ], $pullRequest->reviewers);

        $this->assertSame(PullRequestData::PIPELINE_RUNNING, $provider->pipelineStatus('team/api', '7'));
        $this->assertSame(PullRequestData::PIPELINE_FAILED, $provider->pipelineStatus('team/api', '8'));
        $this->assertSame(PullRequestData::PIPELINE_NONE, $provider->pipelineStatus('team/api', '9'));
    }

    public function testAPullRequestIsReadWithItsDescriptionAndComments()
    {
        $this->register();
        $this->save();
        $forge = $this->fakeForge();
        $forge->open = [$this->pr('7', ['repository' => 'team/api'])];
        $this->sync($forge);
        $id = PullRequest::findWhere(['external_id' => '7'])->id;

        $comment = fn (int $id, string $created, string $body, array $more = []) => [
            'id' => $id,
            'created_on' => $created,
            'content' => ['raw' => $body],
            'user' => ['display_name' => 'Bob'],
            'deleted' => false,
            ...$more,
        ];
        MockServers::getInstance()->set(BitbucketClient::class, HttpMockServer::fromArray([
            '/repositories/team/api/pullrequests/7' => Response::json([
                'id' => 7,
                'title' => 'Add login',
                'state' => 'OPEN',
                'summary' => ['raw' => "## Context\nThe login page"],
                'author' => ['display_name' => 'Alice'],
                'source' => ['branch' => ['name' => 'login'], 'commit' => ['hash' => 'abc']],
                'destination' => ['branch' => ['name' => 'main'], 'repository' => ['full_name' => 'team/api']],
                'links' => ['html' => ['href' => 'https://bitbucket.org/team/api/pull-requests/7']],
            ]),
            '/repositories/team/api/pullrequests/7/diffstat' => Response::json(['values' => [
                ['status' => 'modified', 'lines_added' => 12, 'lines_removed' => 3, 'old' => ['path' => 'src/Login.php'], 'new' => ['path' => 'src/Login.php']],
                ['status' => 'renamed', 'lines_added' => 0, 'lines_removed' => 0, 'old' => ['path' => 'old.md'], 'new' => ['path' => 'docs/new.md']],
                ['status' => 'removed', 'lines_added' => 0, 'lines_removed' => 8, 'old' => ['path' => 'legacy.php'], 'new' => null],
            ]]),
            '/repositories/team/api/pullrequests/7/comments' => function (\Cube\Web\Http\Request $request) use ($comment) {
                return null === $request->param('page')
                    ? Response::json(['values' => [
                        $comment(1, '2026-11-10T10:00:00+00:00', 'Rename this', ['inline' => ['path' => 'src/Login.php', 'from' => null, 'to' => 42], 'resolution' => ['type' => 'comment_resolution']]),
                        $comment(3, '2026-11-10T12:00:00+00:00', 'Why ?'),
                    ], 'next' => '/repositories/team/api/pullrequests/7/comments?page=2'])
                    : Response::json(['values' => [
                        $comment(2, '2026-11-10T11:00:00+00:00', 'Done', ['parent' => ['id' => 1]]),
                        $comment(4, '2026-11-10T13:00:00+00:00', '', ['deleted' => true]),
                        $comment(5, '2026-11-10T14:00:00+00:00', 'My draft', ['pending' => true]),
                    ]]);
            },
        ]));

        $read = $this->get("/api/pull-requests/{$id}")->assertOk()->json();
        $this->assertSame([$id, '7', 'Add login', "## Context\nThe login page"], [$read['id'], $read['number'], $read['title'], $read['description']]);
        $this->assertSame(['Rename this', 'Done', 'Why ?'], array_column($read['comments'], 'body'));
        $this->assertSame([null, '1', null], array_column($read['comments'], 'parent'));
        $this->assertSame([true, true, false], array_column($read['comments'], 'resolved'));
        $this->assertSame(['src/Login.php', 42], [$read['comments'][0]['path'], $read['comments'][0]['line']]);
        $this->assertNull($read['comments'][2]['path']);
        $this->assertSame(['src/Login.php', 'docs/new.md', 'legacy.php'], array_column($read['files'], 'path'));
        $this->assertSame([null, 'old.md', null], array_column($read['files'], 'previous_path'));
        $this->assertSame(['modified', 'renamed', 'removed'], array_column($read['files'], 'status'));

        // The same pull request, by its repository and number
        $this->assertSame($read, $this->get('/api/repositories/api/pull-requests/7')->assertOk()->json());

        $unresolved = $this->get("/api/pull-requests/{$id}?unresolved=1")->assertOk()->json();
        $this->assertSame(['Why ?'], array_column($unresolved['comments'], 'body'));

        $this->get('/api/pull-requests/999')->assertNotFound();

        Authentication::getInstance()->logout();
        SelectedWorkspace::unset();
        $this->register('bob@example.com');
        $this->get("/api/pull-requests/{$id}")->assertNotFound();
    }

    private function otherPullRequest(int $id, string $branch): array
    {
        return [
            'id' => $id,
            'title' => "Change of Bob {$id}",
            'state' => 'OPEN',
            'author' => ['display_name' => 'Bob'],
            'comment_count' => 2,
            'summary' => ['raw' => 'Please review'],
            'source' => ['branch' => ['name' => $branch], 'commit' => ['hash' => 'def']],
            'destination' => ['branch' => ['name' => 'main'], 'repository' => ['full_name' => 'team/api']],
            'links' => ['html' => ['href' => "https://bitbucket.org/team/api/pull-requests/{$id}"]],
            'participants' => [['role' => 'REVIEWER', 'approved' => false, 'state' => null, 'user' => ['account_id' => 'me', 'display_name' => 'Alice']]],
        ];
    }

    private const DIFF = "diff --git a/src/Login.php b/src/Login.php\n--- a/src/Login.php\n+++ b/src/Login.php\n@@ -1 +1 @@\n-old\n+new\n"
        ."diff --git a/docs/a.md b/docs/a.md\n--- a/docs/a.md\n+++ b/docs/a.md\n@@ -1 +1 @@\n-a\n+b\n";

    private function fakeRepository(?Response $diffstat = null): void
    {
        MockServers::getInstance()->set(BitbucketClient::class, HttpMockServer::fromArray([
            '/repositories/team/api/pullrequests' => function (\Cube\Web\Http\Request $request) {
                $this->searched = $request->all();

                return Response::json(['values' => [$this->otherPullRequest(30, 'feature-bob'), $this->otherPullRequest(7, 'login')]]);
            },
            '/repositories/team/api/pullrequests/30' => Response::json($this->otherPullRequest(30, 'feature-bob')),
            '/repositories/team/api/pullrequests/30/comments' => Response::json(['values' => []]),
            '/repositories/team/api/pullrequests/30/diffstat' => $diffstat ?? Response::json(['values' => []]),
            '/repositories/team/api/pullrequests/30/diff' => fn () => new Response(200, self::DIFF, ['Content-Type' => 'text/plain']),
            '/repositories/team/api/pullrequests/31/diff' => fn () => new Response(200, str_repeat('+', 300 * 1024), ['Content-Type' => 'text/plain']),
        ]));
    }

    private array $searched = [];

    public function testAnyPullRequestOfARepositoryIsFoundByItsBranch()
    {
        $this->register();
        $this->save();
        $forge = $this->fakeForge();
        $forge->open = [$this->pr('7', ['repository' => 'team/api'])];
        $this->sync($forge);
        $this->fakeRepository();

        $found = $this->get('/api/repositories/api/pull-requests?branch=feature-"bob"')->assertOk()->json();
        $this->assertSame('source.branch.name = "feature-\\"bob\\""', $this->searched['q']);
        $this->assertSame(['OPEN', '20', '-updated_on'], [$this->searched['state'], (string) $this->searched['pagelen'], $this->searched['sort']]);
        $this->assertSame(['30', '7'], array_column($found, 'number'));
        // Only the followed one has a Tower id
        $this->assertSame([null, PullRequest::findWhere(['external_id' => '7'])->id], array_column($found, 'id'));
        $this->assertSame([['name' => 'Alice', 'status' => 'pending']], $found[0]['reviewers']);

        $this->get('/api/repositories/api/pull-requests?state=merged&limit=5')->assertOk();
        $this->assertSame(['MERGED', '5'], [$this->searched['state'], (string) $this->searched['pagelen']]);
        $this->assertArrayNotHasKey('q', $this->searched);
        $this->get('/api/repositories/api/pull-requests?state=closed')->assertUnprocessableContent();
        $this->get('/api/repositories/api/pull-requests?limit=500')->assertUnprocessableContent();
        $this->get('/api/repositories/other/pull-requests')->assertNotFound();

        // No route takes it : the frontend fallback may answer, Bitbucket never does
        $this->searched = [];
        $this->get('/api/repositories/.hidden/pull-requests');
        $this->assertSame([], $this->searched);

        $read = $this->get('/api/repositories/api/pull-requests/30')->assertOk()->json();
        $this->assertSame([null, 'Bob', 'Please review'], [$read['id'], $read['author'], $read['description']]);
    }

    public function testAPullRequestIsReadWithoutItsFilesWhenTheTokenCannotReadTheRepository()
    {
        $this->register();
        $this->save();
        $this->fakeRepository(Response::json(['type' => 'error', 'error' => ['message' => 'Your credentials lack one or more required privilege scopes.']], 403));

        $read = $this->get('/api/repositories/api/pull-requests/30')->assertOk()->json();
        $this->assertSame(['Please review', [], null], [$read['description'], $read['comments'], $read['files']]);
    }

    public function testTheDiffIsTextNarrowedByPath()
    {
        $this->register();
        $this->save();
        $this->fakeRepository();

        $this->get('/api/repositories/api/pull-requests/30/diff')->assertOk()->assertHeaderEqual('content-type', 'text/plain; charset=utf-8');
        $this->assertSame(self::DIFF, $this->get('/api/repositories/api/pull-requests/30/diff')->body());

        $docs = $this->get('/api/repositories/api/pull-requests/30/diff?path=docs/')->assertOk()->body();
        $this->assertStringStartsWith('diff --git a/docs/a.md', $docs);
        $this->assertStringNotContainsString('Login', $docs);
        $this->assertStringContainsString('Login', $this->get('/api/repositories/api/pull-requests/30/diff?path=src/Login.php')->body());
        $this->get('/api/repositories/api/pull-requests/30/diff?path=src/Log')->assertNotFound();

        $this->get('/api/repositories/api/pull-requests/31/diff')->assertResponseCode(413);
        $this->get('/api/repositories/api/pull-requests/32/diff')->assertNotFound();
    }

    public function testWithoutIntegrationNoRepositoryIsRead()
    {
        $this->register();
        $this->fakeRepository();

        $this->get('/api/repositories/api/pull-requests')->assertNotFound();
        $this->get('/api/repositories/api/pull-requests/30')->assertNotFound();
        $this->get('/api/repositories/api/pull-requests/30/diff')->assertNotFound();
        $this->postJson('/api/repositories/api/pull-requests', ['title' => 'Add login', 'source_branch' => 'login'])->assertNotFound();
        $this->putJson('/api/repositories/api/pull-requests/30/ready')->assertNotFound();
        $this->postJson('/api/repositories/api/pull-requests/30/comments', ['body' => 'Hello'])->assertNotFound();
        $this->putJson('/api/repositories/api/pull-requests/30/comments/1/resolution', ['resolved' => true])->assertNotFound();
    }

    private array $posted = [];

    private function fakeCommentedRepository(?Response $refusal = null): void
    {
        MockServers::getInstance()->set(BitbucketClient::class, HttpMockServer::fromRoutes(
            Route::post('/repositories/team/api/pullrequests/7/comments', function (\Cube\Web\Http\Request $request) use ($refusal) {
                $this->posted[] = $request->getJSON();

                return $refusal ?? Response::json([
                    'id' => 40 + count($this->posted),
                    'created_on' => '2026-12-02T10:00:00+00:00',
                    'content' => ['raw' => $request->getJSON()['content']['raw']],
                    'user' => ['display_name' => 'Alice'],
                    ...array_intersect_key($request->getJSON(), ['parent' => true, 'inline' => true]),
                ], 201);
            }),
            Route::get('/repositories/team/api/pullrequests/7', fn () => Response::json([
                ...$this->otherPullRequest(7, 'login'),
                'author' => ['display_name' => 'Alice'],
                'comment_count' => count($this->posted),
            ])),
        ));
    }

    public function testAPullRequestIsCommentedAndAnswered()
    {
        $this->register();
        $this->save();
        $forge = $this->fakeForge();
        $forge->open = [$this->pr('7', ['sourceBranch' => 'login'])];
        $this->sync($forge);
        $this->fakeCommentedRepository();

        $posted = $this->postJson('/api/repositories/api/pull-requests/7/comments', ['body' => '  Looks good  '])->assertCreated()->json();
        $this->assertSame(['id' => '41', 'parent' => null, 'author' => 'Alice', 'created' => '2026-12-02T10:00:00+00:00', 'body' => 'Looks good', 'path' => null, 'line' => null, 'resolved' => false], $posted);
        $this->assertSame(['content' => ['raw' => 'Looks good']], $this->posted[0]);

        $inline = $this->postJson('/api/repositories/api/pull-requests/7/comments', ['body' => 'Rename this', 'path' => 'src/Login.php', 'line' => 42])->assertCreated()->json();
        $this->assertSame(['path' => 'src/Login.php', 'to' => 42], $this->posted[1]['inline']);
        $this->assertSame(['src/Login.php', 42], [$inline['path'], $inline['line']]);

        $this->postJson('/api/repositories/api/pull-requests/7/comments', ['body' => 'On the whole file', 'path' => 'src/Login.php'])->assertCreated();
        $this->assertSame(['path' => 'src/Login.php'], $this->posted[2]['inline']);

        $reply = $this->postJson('/api/repositories/api/pull-requests/7/comments', ['body' => 'Done', 'parent' => 41])->assertCreated()->json();
        $this->assertSame(['id' => 41], $this->posted[3]['parent']);
        $this->assertArrayNotHasKey('inline', $this->posted[3]);
        $this->assertSame('41', $reply['parent']);

        // Each comment of a followed pull request is logged as the user's, then the sync sees nothing new
        $this->assertSame(4, (int) PullRequest::findWhere(['external_id' => '7'])->comment_count);
        $commented = array_values(array_filter($this->get('/api/history')->assertOk()->json(), fn (array $line) => 'pr.commented' === $line['type']));
        $this->assertCount(4, $commented);
        $this->assertSame(['user'], array_values(array_unique(array_column($commented, 'origin'))));
        $forge->open = [$this->pr('7', ['sourceBranch' => 'login', 'commentCount' => 4])];
        $this->sync($forge);
        $this->assertCount(4, array_filter($this->historyTypes(), fn (string $type) => 'pr.commented' === $type));

        $this->postJson('/api/repositories/api/pull-requests/7/comments', ['body' => '   '])->assertUnprocessableContent();
        $this->postJson('/api/repositories/api/pull-requests/7/comments', ['body' => 'Here', 'line' => 3])->assertUnprocessableContent();
        $this->postJson('/api/repositories/api/pull-requests/7/comments', ['body' => 'Here', 'parent' => '41', 'path' => 'src/Login.php'])->assertUnprocessableContent();
        $this->postJson('/api/repositories/api/pull-requests/7/comments', ['body' => 'Here', 'parent' => 'abc'])->assertUnprocessableContent();
        $this->postJson('/api/repositories/api/pull-requests/7/comments', ['body' => 'Here', 'path' => 'a.php', 'line' => 0])->assertUnprocessableContent();
        $this->assertCount(4, $this->posted);
    }

    public function testARefusedCommentGivesTheReasonOfBitbucket()
    {
        $this->register();
        $this->save();
        $this->fakeCommentedRepository(Response::json(['type' => 'error', 'error' => ['message' => 'Your credentials lack one or more required privilege scopes.']], 403));

        $refused = $this->postJson('/api/repositories/api/pull-requests/7/comments', ['body' => 'Hello'])->assertUnprocessableContent()->json();
        $this->assertSame('Your credentials lack one or more required privilege scopes.', $refused['error']);

        $this->fakeCommentedRepository(Response::json(['type' => 'error', 'error' => ['message' => 'No such comment']], 404));
        $this->postJson('/api/repositories/api/pull-requests/7/comments', ['body' => 'Hello', 'parent' => '999'])->assertNotFound();

        // Not followed : nothing to log
        $this->assertSame([], $this->historyTypes());
    }

    public function testAThreadIsResolvedThenReopened()
    {
        $this->register();
        $this->save();
        $calls = [];
        MockServers::getInstance()->set(BitbucketClient::class, HttpMockServer::fromRoutes(
            Route::post('/repositories/team/api/pullrequests/7/comments/41/resolve', function () use (&$calls) {
                $calls[] = 'resolve';

                return Response::json(['type' => 'comment_resolution', 'created_on' => '2026-12-02T10:00:00+00:00']);
            }),
            Route::delete('/repositories/team/api/pullrequests/7/comments/41/resolve', function () use (&$calls) {
                $calls[] = 'reopen';

                return new Response(204, '');
            }),
            Route::post('/repositories/team/api/pullrequests/7/comments/42/resolve', fn () => Response::json(['type' => 'error', 'error' => ['message' => 'Comment is already resolved.']], 409)),
        ));

        $this->assertSame(['comment' => '41', 'resolved' => true], $this->putJson('/api/repositories/api/pull-requests/7/comments/41/resolution', ['resolved' => true])->assertOk()->json());
        $this->assertSame(['comment' => '41', 'resolved' => false], $this->putJson('/api/repositories/api/pull-requests/7/comments/41/resolution', ['resolved' => false])->assertOk()->json());
        $this->assertSame(['resolve', 'reopen'], $calls);

        $this->assertSame('Comment is already resolved.', $this->putJson('/api/repositories/api/pull-requests/7/comments/42/resolution', ['resolved' => true])->assertUnprocessableContent()->json()['error']);
        $this->putJson('/api/repositories/api/pull-requests/7/comments/41/resolution', [])->assertUnprocessableContent();
    }

    private array $opened = [];

    private array $updated = [];

    private function fakeOpeningRepository(?Response $refusal = null): void
    {
        $created = fn (bool $draft) => [...$this->otherPullRequest(50, 'feature-x'), 'author' => ['display_name' => 'Alice'], 'comment_count' => 0, 'participants' => [], 'draft' => $draft];

        MockServers::getInstance()->set(BitbucketClient::class, HttpMockServer::fromRoutes(
            Route::post('/repositories/team/api/pullrequests', function (\Cube\Web\Http\Request $request) use ($refusal, $created) {
                $this->opened[] = $request->getJSON();

                return $refusal ?? Response::json($created($request->getJSON()['draft']), 201);
            }),
            Route::get('/repositories/team/api/pullrequests/50/diffstat', fn () => Response::json(['values' => []])),
            Route::get('/repositories/team/api/pullrequests/50', fn () => Response::json($created(true))),
            Route::put('/repositories/team/api/pullrequests/50', function (\Cube\Web\Http\Request $request) use ($created) {
                $this->updated[] = $request->getJSON();

                return Response::json($created($request->getJSON()['draft']));
            }),
        ));
    }

    public function testAPullRequestIsOpenedAsADraft()
    {
        $this->register();
        $this->save();
        $this->sync($this->fakeForge());
        $this->fakeOpeningRepository();

        $opened = $this->postJson('/api/repositories/api/pull-requests', ['title' => 'Add login', 'source_branch' => 'feature-x', 'description' => '## Why'])->assertCreated()->json();
        $this->assertSame(['title' => 'Add login', 'description' => '## Why', 'source' => ['branch' => ['name' => 'feature-x']], 'draft' => true], $this->opened[0]);
        $this->assertSame(['50', true, [], []], [$opened['number'], $opened['draft'], $opened['comments'], $opened['files']]);

        // Followed right away, its opening logged as the user's
        $row = PullRequest::findWhere(['external_id' => '50']);
        $this->assertSame($row->id, $opened['id']);
        $this->assertSame([true, PullRequestData::PIPELINE_PENDING], [(bool) $row->draft, $row->pipeline_status]);
        $history = $this->get('/api/history')->assertOk()->json();
        $this->assertSame([['pr.opened', 'user']], array_map(fn (array $line) => [$line['type'], $line['origin']], $history));

        $forge = $this->fakeForge();
        $forge->open = [$this->pr('50', ['draft' => true])];
        $this->sync($forge);
        $this->assertSame(['pr.opened'], array_values(array_filter($this->historyTypes(), fn (string $type) => 'pr.opened' === $type)));

        $this->postJson('/api/repositories/api/pull-requests', ['title' => 'Add login', 'source_branch' => 'feature-x', 'target_branch' => 'develop', 'draft' => false])->assertCreated();
        $this->assertSame([['branch' => ['name' => 'develop']], false, ''], [$this->opened[1]['destination'], $this->opened[1]['draft'], $this->opened[1]['description']]);

        $this->postJson('/api/repositories/api/pull-requests', ['source_branch' => 'feature-x'])->assertUnprocessableContent();
        $this->postJson('/api/repositories/api/pull-requests', ['title' => 'Add login'])->assertUnprocessableContent();
        $this->postJson('/api/repositories/api/pull-requests', ['title' => '  ', 'source_branch' => 'feature-x'])->assertUnprocessableContent();
        $this->assertCount(2, $this->opened);
    }

    public function testADraftIsMarkedReady()
    {
        $this->register();
        $this->save();
        $this->sync($this->fakeForge());
        $this->fakeOpeningRepository();
        $this->postJson('/api/repositories/api/pull-requests', ['title' => 'Add login', 'source_branch' => 'feature-x'])->assertCreated();

        $ready = $this->putJson('/api/repositories/api/pull-requests/50/ready')->assertOk()->json();
        $this->assertSame([['title' => 'Change of Bob 50', 'draft' => false]], $this->updated);
        $this->assertSame(['50', false], [$ready['number'], $ready['draft']]);
        $this->assertFalse((bool) PullRequest::findWhere(['external_id' => '50'])->draft);
        $this->assertSame(['pr.ready', 'user'], [$this->get('/api/history')->assertOk()->json()[0]['type'], $this->get('/api/history')->assertOk()->json()[0]['origin']]);

        $this->putJson('/api/repositories/api/pull-requests/51/ready')->assertNotFound();
    }

    public function testARefusedOpeningGivesTheReasonOfBitbucket()
    {
        $this->register();
        $this->save();
        $this->fakeOpeningRepository(Response::json(['type' => 'error', 'error' => ['message' => 'There are no changes to be pulled']], 400));

        $refused = $this->postJson('/api/repositories/api/pull-requests', ['title' => 'Add login', 'source_branch' => 'feature-x'])->assertUnprocessableContent()->json();
        $this->assertSame('There are no changes to be pulled', $refused['error']);
        $this->assertNull(PullRequest::findWhere(['external_id' => '50']));
    }
}
