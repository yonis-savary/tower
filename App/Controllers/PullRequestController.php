<?php

namespace App\Controllers;

use App\Domain\Integrations\PullRequestComment;
use App\Domain\Integrations\PullRequestContent;
use App\Domain\Integrations\PullRequestData;
use App\Domain\Integrations\PullRequestRefusal;
use App\Domain\Integrations\PullRequestService;
use App\Mcp\McpTool;
use App\Middlewares\IsAuthenticated;
use App\Models\PullRequest;
use App\Models\PullRequestApprovals;
use App\Requests\CommentPullRequestRequest;
use App\Requests\CreatePullRequestRequest;
use App\Requests\PullRequestDiffRequest;
use App\Requests\ReadPullRequestRequest;
use App\Requests\ResolvePullRequestThreadRequest;
use App\Requests\SearchPullRequestsRequest;
use App\Resources\PullRequestApprovalResource;
use App\Resources\PullRequestResource;
use Cube\Data\Bunch;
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

class PullRequestController extends Controller
{
    // A repository slug, without its workspace : never a path out of it
    private const REPOSITORY = '[A-Za-z0-9_-][A-Za-z0-9._-]*';
    // About 70 000 tokens : more would fill the context of an agent
    private const MAX_DIFF_BYTES = 256 * 1024;

    private const CONTENT_EXAMPLE = [
        'id' => 4, 'number' => '12', 'repository' => 'team/api', 'url' => 'https://bitbucket.org/team/api/pull-requests/12',
        'title' => 'Add login', 'author' => 'Alice', 'state' => 'open', 'draft' => false, 'source_branch' => 'login', 'target_branch' => 'main',
        'description' => '## Context',
        'files' => [['path' => 'src/Login.php', 'previous_path' => null, 'status' => 'modified', 'lines_added' => 12, 'lines_removed' => 3]],
        'comments' => [['id' => '301', 'parent' => null, 'author' => 'Bob', 'created' => '2026-11-10T10:00:00.000000+00:00', 'body' => 'Rename this', 'path' => 'src/Login.php', 'line' => 42, 'resolved' => false]],
    ];

    public function __construct(
        protected Authentication $authentication,
        protected PullRequestService $pullRequests,
    ) {}

    public function routes(Router $router): void
    {
        $router->group('/api', middlewares: [IsAuthenticated::class], routes: [
            Route::get('/pull-requests', [self::class, 'list']),
            Route::get('/pull-requests/approvals', [self::class, 'approvals']),
            Route::get('/pull-requests/{int:pullRequest}', [self::class, 'read']),
            Route::get('/repositories/{'.self::REPOSITORY.':repository}/pull-requests', [self::class, 'search']),
            Route::post('/repositories/{'.self::REPOSITORY.':repository}/pull-requests', [self::class, 'create']),
            Route::get('/repositories/{'.self::REPOSITORY.':repository}/pull-requests/{int:number}', [self::class, 'readInRepository']),
            Route::put('/repositories/{'.self::REPOSITORY.':repository}/pull-requests/{int:number}/ready', [self::class, 'markReady']),
            Route::get('/repositories/{'.self::REPOSITORY.':repository}/pull-requests/{int:number}/diff', [self::class, 'diff']),
            Route::post('/repositories/{'.self::REPOSITORY.':repository}/pull-requests/{int:number}/comments', [self::class, 'comment']),
            Route::put('/repositories/{'.self::REPOSITORY.':repository}/pull-requests/{int:number}/comments/{int:comment}/resolution', [self::class, 'resolveThread']),
        ]);
    }

    #[Endpoint('List pull requests', 'The open and recently closed pull requests of the current workspace', 'listPullRequests')]
    #[ResourceResponse(PullRequestResource::class, isArray: true, description: 'The stored pull requests')]
    #[McpTool('list_pull_requests')]
    public function list(Request $request): Response
    {
        $rows = PullRequest::select()
            ->where('workspace', currentWorkspaceId())
            ->order('id', 'DESC')
            ->fetch();

        return Response::json(PullRequestResource::of(Bunch::wrap($rows)));
    }

    #[Endpoint('List pull request approvals', 'The reviewers of every stored pull request of the current workspace', 'listPullRequestApprovals')]
    #[ResourceResponse(PullRequestApprovalResource::class, isArray: true, description: 'The reviewers')]
    public function approvals(Request $request): Response
    {
        $workspace = currentWorkspaceId();
        $rows = PullRequestApprovals::select()->whereRaw("pull_request IN (SELECT id FROM pull_request WHERE workspace = {$workspace})")->fetch();

        return Response::json(PullRequestApprovalResource::of(Bunch::wrap($rows)));
    }

    #[Endpoint('Read pull request', 'Reads a stored pull request (its `id` from listPullRequests) from its forge, as readRepositoryPullRequest does', 'readPullRequest')]
    #[RawResponse(self::CONTENT_EXAMPLE, description: 'The pull request')]
    #[RawResponse(['error' => 'Pull request not found'], responseCode: StatusCode::NOT_FOUND, description: 'Not stored in the current workspace, or the forge does not know it anymore')]
    #[McpTool('get_pull_request')]
    public function read(ReadPullRequestRequest $request, int $pullRequest): Response
    {
        $workspace = currentWorkspaceId();
        $found = $this->pullRequests->find($workspace, $pullRequest);
        $content = $found ? $this->pullRequests->content($found) : null;

        return $content
            ? Response::json($this->pullRequests->contentPayload($workspace, $content, (bool) $request->validated('unresolved')))
            : $this->pullRequestNotFound();
    }

    #[Endpoint('Search repository pull requests', 'Lists the pull requests of a repository of the Bitbucket workspace, read from Bitbucket : anyone\'s, followed by Tower or not, the most recently updated first. `repository` is its slug, without the workspace (`api` for `team/api`). Find the pull request of a branch with `branch` (its source branch) ; `state` defaults to `open`, `limit` to '.SearchPullRequestsRequest::DEFAULT_LIMIT.'. `id` is the id of listPullRequests when Tower follows it, else null', 'searchRepositoryPullRequests')]
    #[RawResponse([['id' => null, 'number' => '12', 'repository' => 'team/api', 'url' => 'https://bitbucket.org/team/api/pull-requests/12', 'title' => 'Add login', 'author' => 'Bob', 'state' => 'open', 'draft' => false, 'source_branch' => 'login', 'target_branch' => 'main', 'comment_count' => 3, 'reviewers' => [['name' => 'Alice', 'status' => 'pending']]]], description: 'The pull requests')]
    #[RawResponse(['error' => 'Repository not found'], responseCode: StatusCode::NOT_FOUND, description: 'No Bitbucket integration, or no such repository the account can read')]
    #[McpTool('search_repository_pull_requests')]
    public function search(SearchPullRequestsRequest $request, string $repository): Response
    {
        $validated = $request->validated();
        $workspace = currentWorkspaceId();
        $found = $this->pullRequests->search(
            $workspace,
            $repository,
            $validated['branch'] ?? null,
            $validated['state'] ?? PullRequestData::STATE_OPEN,
            $validated['limit'] ?? SearchPullRequestsRequest::DEFAULT_LIMIT,
        );

        return null === $found
            ? Response::json(['error' => 'Repository not found'], StatusCode::NOT_FOUND)
            : Response::json($this->pullRequests->searchPayload($workspace, $found));
    }

    #[Endpoint('Read repository pull request', 'Reads any pull request of a repository of the Bitbucket workspace by its number, followed by Tower or not, to review it : its description in Markdown, the files it changes (`files`, with their added and removed lines, null when the Bitbucket token lacks the `read:repository` scope), and its comments in Markdown, oldest first. A reply carries the id of the comment it answers in `parent`, an inline comment its file in `path` and its line in `line` (null for a general comment), and `resolved` tells whether its thread is resolved. Narrow to the threads still open with `unresolved`. `repository` is its slug, without the workspace (`api` for `team/api`)', 'readRepositoryPullRequest')]
    #[RawResponse(self::CONTENT_EXAMPLE, description: 'The pull request')]
    #[RawResponse(['error' => 'Pull request not found'], responseCode: StatusCode::NOT_FOUND, description: 'No Bitbucket integration, or no such pull request the account can read')]
    #[McpTool('get_repository_pull_request')]
    public function readInRepository(ReadPullRequestRequest $request, string $repository, int $number): Response
    {
        $workspace = currentWorkspaceId();
        $content = $this->pullRequests->repositoryContent($workspace, $repository, (string) $number);

        return $content
            ? Response::json($this->pullRequests->contentPayload($workspace, $content, (bool) $request->validated('unresolved')))
            : $this->pullRequestNotFound();
    }

    #[Endpoint('Read pull request diff', 'The unified diff of a pull request of a repository of the Bitbucket workspace, as text, from the point where its source branch left the target one. `repository` is its slug, without the workspace (`api` for `team/api`). Over 256 KiB, narrow with `path` : a file, or a directory for every file under it (see `files` of readRepositoryPullRequest)', 'readPullRequestDiff')]
    #[RawResponse(['error' => 'Pull request not found'], responseCode: StatusCode::NOT_FOUND, description: 'No Bitbucket integration, no such pull request the account can read, or no change at `path`')]
    #[RawResponse(['error' => 'Diff too large'], responseCode: StatusCode::CONTENT_TOO_LARGE, description: 'Over 256 KiB : narrow with `path`')]
    #[McpTool('get_pull_request_diff')]
    public function diff(PullRequestDiffRequest $request, string $repository, int $number): Response
    {
        $path = $request->validated('path');
        $diff = $this->pullRequests->diff(currentWorkspaceId(), $repository, (string) $number, $path);
        if (null === $diff)
            return $this->pullRequestNotFound();
        if ('' === $diff)
            return Response::json(['error' => "No change at {$path}"], StatusCode::NOT_FOUND);

        if (strlen($diff) > self::MAX_DIFF_BYTES)
            return Response::json(['error' => 'Diff too large : '.strlen($diff).' bytes, '.self::MAX_DIFF_BYTES.' at most. Narrow with path, a file or a directory'], StatusCode::CONTENT_TOO_LARGE);

        return new Response(StatusCode::OK, $diff, ['Content-Type' => 'text/plain; charset=utf-8']);
    }

    #[Endpoint('Create pull request', 'Opens a pull request in a repository of the Bitbucket workspace, with the Bitbucket account of the integration (its token needs the `write:pullrequest` scope), as a draft unless `draft` is false : markPullRequestReady takes it out of draft later. `source_branch` must already be pushed ; `target_branch` defaults to the main branch of the repository, `description` is Markdown. Tower follows it right away, like every pull request of the account. Answers it as readRepositoryPullRequest does. `repository` is its slug, without the workspace (`api` for `team/api`)', 'createPullRequest')]
    #[RawResponse([...self::CONTENT_EXAMPLE, 'draft' => true, 'comments' => []], responseCode: StatusCode::CREATED, description: 'The opened pull request')]
    #[RawResponse(['error' => 'Repository not found'], responseCode: StatusCode::NOT_FOUND, description: 'No Bitbucket integration, or no such repository the account can read')]
    #[RawResponse(['error' => 'There are no changes to be pulled'], responseCode: StatusCode::UNPROCESSABLE_CONTENT, description: 'Bitbucket refused it, for example an unknown or unpushed branch, a branch without change, or a token without the write scope')]
    #[McpTool('create_pull_request', write: true)]
    public function create(CreatePullRequestRequest $request, string $repository): Response
    {
        $validated = $request->validated();
        $workspace = currentWorkspaceId();
        $created = $this->pullRequests->create(
            $workspace,
            $this->authentication->userId(),
            $repository,
            $validated['title'],
            $validated['source_branch'],
            $validated['target_branch'] ?? null,
            $validated['description'] ?? '',
            $validated['draft'] ?? true,
        );

        return $created instanceof PullRequestContent
            ? Response::json($this->pullRequests->contentPayload($workspace, $created), StatusCode::CREATED)
            : $this->refused($created);
    }

    #[Endpoint('Mark pull request ready', 'Takes a draft pull request of a repository of the Bitbucket workspace out of draft, so that its reviewers are asked. Needs the `write:pullrequest` scope, like createPullRequest. Answers it as searchRepositoryPullRequests lists it. `repository` is its slug, without the workspace (`api` for `team/api`)', 'markPullRequestReady')]
    #[RawResponse(['id' => 4, 'number' => '12', 'repository' => 'team/api', 'url' => 'https://bitbucket.org/team/api/pull-requests/12', 'title' => 'Add login', 'author' => 'Alice', 'state' => 'open', 'draft' => false, 'source_branch' => 'login', 'target_branch' => 'main', 'comment_count' => 0, 'reviewers' => []], description: 'The pull request out of draft')]
    #[RawResponse(['error' => 'Pull request not found'], responseCode: StatusCode::NOT_FOUND, description: 'No Bitbucket integration, or no such pull request the account can read')]
    #[RawResponse(['error' => 'Your credentials lack one or more required privilege scopes.'], responseCode: StatusCode::UNPROCESSABLE_CONTENT, description: 'Bitbucket refused it, for example a token without the write scope or a closed pull request')]
    #[McpTool('mark_pull_request_ready', write: true)]
    public function markReady(Request $request, string $repository, int $number): Response
    {
        $workspace = currentWorkspaceId();
        $ready = $this->pullRequests->markReady($workspace, $this->authentication->userId(), $repository, (string) $number);

        return $ready instanceof PullRequestData
            ? Response::json($this->pullRequests->searchPayload($workspace, [$ready])[0])
            : $this->refused($ready);
    }

    #[Endpoint('Comment pull request', 'Posts a comment in Markdown on a pull request of a repository of the Bitbucket workspace, with the Bitbucket account of the integration (its token needs the `write:pullrequest` scope). Answer a comment with `parent`, its id from readRepositoryPullRequest : the reply joins its thread, at its file and line. Otherwise give `path` for a comment on a file, and `line` for one of its lines in the new version, or neither for a general comment. `repository` is its slug, without the workspace (`api` for `team/api`)', 'commentPullRequest')]
    #[RawResponse(self::CONTENT_EXAMPLE['comments'][0], responseCode: StatusCode::CREATED, description: 'The posted comment')]
    #[RawResponse(['error' => 'Pull request not found'], responseCode: StatusCode::NOT_FOUND, description: 'No Bitbucket integration, or no such pull request or parent comment the account can read')]
    #[RawResponse(['error' => 'Your credentials lack one or more required privilege scopes.'], responseCode: StatusCode::UNPROCESSABLE_CONTENT, description: 'Bitbucket refused the comment, for example a token without the write scope or a line out of the diff')]
    #[McpTool('comment_pull_request', write: true)]
    public function comment(CommentPullRequestRequest $request, string $repository, int $number): Response
    {
        $validated = $request->validated();
        $posted = $this->pullRequests->comment(
            currentWorkspaceId(),
            $this->authentication->userId(),
            $repository,
            (string) $number,
            $validated['body'],
            $validated['parent'] ?? null,
            $validated['path'] ?? null,
            $validated['line'] ?? null,
        );

        return $posted instanceof PullRequestComment
            ? Response::json($this->pullRequests->commentPayload($posted), StatusCode::CREATED)
            : $this->refused($posted);
    }

    #[Endpoint('Resolve pull request thread', 'Resolves a thread of comments of a pull request of a repository of the Bitbucket workspace, or reopens it with `resolved` false. `comment` is the id of the first comment of the thread, the one whose `parent` is null in readRepositoryPullRequest. Needs the `write:pullrequest` scope, like commentPullRequest', 'resolvePullRequestThread')]
    #[RawResponse(['comment' => '301', 'resolved' => true], description: 'The thread in its new state')]
    #[RawResponse(['error' => 'Pull request not found'], responseCode: StatusCode::NOT_FOUND, description: 'No Bitbucket integration, or no such pull request or comment the account can read')]
    #[RawResponse(['error' => 'Comment is already resolved.'], responseCode: StatusCode::UNPROCESSABLE_CONTENT, description: 'Bitbucket refused, for example a thread already in that state or a reply instead of the first comment')]
    #[McpTool('resolve_pull_request_thread', write: true)]
    public function resolveThread(ResolvePullRequestThreadRequest $request, string $repository, int $number, int $comment): Response
    {
        $resolved = $request->validated('resolved');
        $refusal = $this->pullRequests->resolveThread(currentWorkspaceId(), $repository, (string) $number, (string) $comment, $resolved);

        return null === $refusal
            ? Response::json(['comment' => (string) $comment, 'resolved' => $resolved])
            : $this->refused($refusal);
    }

    private function refused(PullRequestRefusal $refusal): Response
    {
        return Response::json(['error' => $refusal->message], $refusal->notFound ? StatusCode::NOT_FOUND : StatusCode::UNPROCESSABLE_CONTENT);
    }

    private function pullRequestNotFound(): Response
    {
        return Response::json(['error' => 'Pull request not found'], StatusCode::NOT_FOUND);
    }
}
