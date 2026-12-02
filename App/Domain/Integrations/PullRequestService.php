<?php

namespace App\Domain\Integrations;

use App\Domain\History\HistoryService;
use App\Domain\Integrations\PullRequestChanges\Commented;
use App\Domain\Integrations\PullRequestChanges\Ready;
use App\Models\Integration;
use App\Models\PullRequest;

/**
 * Reads pull requests from their forge on demand : the stored state has neither their description,
 * their comments nor their diff, and only holds the followed ones.
 */
class PullRequestService
{
    public function __construct(
        protected IntegrationService $integrations,
        protected IntegrationEvents $integrationEvents,
        protected PullRequestSync $sync,
        protected Commented $commented,
        protected Ready $ready,
    ) {}

    public function find(int $workspace, int $id): ?PullRequest
    {
        return PullRequest::findWhere(['id' => $id, 'workspace' => $workspace]);
    }

    /**
     * @return ?PullRequestContent null when the forge does not know it anymore
     */
    public function content(PullRequest $pullRequest): ?PullRequestContent
    {
        return $this->provider(Integration::find($pullRequest->integration))->pullRequestContent($pullRequest->repository, $pullRequest->external_id);
    }

    /**
     * @param string $repository Its slug in the forge workspace of the integration
     *
     * @return ?PullRequestContent null without integration, or when the forge does not know it
     */
    public function repositoryContent(int $workspace, string $repository, string $number): ?PullRequestContent
    {
        return $this->inRepository($workspace, $repository, fn (PullRequestProvider $provider, string $fullName) => $provider->pullRequestContent($fullName, $number));
    }

    /**
     * @return ?list<PullRequestData> null without integration, or when the forge does not know the repository
     */
    public function search(int $workspace, string $repository, ?string $branch, string $state, int $limit): ?array
    {
        return $this->inRepository($workspace, $repository, fn (PullRequestProvider $provider, string $fullName) => $provider->searchPullRequests($fullName, $branch, $state, $limit));
    }

    /**
     * @param ?string $path Only the files at this path, or under this directory
     *
     * @return ?string null without integration, or when the forge does not know it
     */
    public function diff(int $workspace, string $repository, string $number, ?string $path = null): ?string
    {
        $diff = $this->inRepository($workspace, $repository, fn (PullRequestProvider $provider, string $fullName) => $provider->pullRequestDiff($fullName, $number));

        return null === $diff || null === $path ? $diff : $this->onlyPath($diff, $path);
    }

    /**
     * @param ?string $targetBranch null for the main branch of the repository
     */
    public function create(int $workspace, int $user, string $repository, string $title, string $sourceBranch, ?string $targetBranch, string $description, bool $draft): PullRequestContent|PullRequestRefusal
    {
        return $this->inRepository($workspace, $repository, function (PullRequestProvider $provider, string $fullName, Integration $integration) use ($user, $title, $sourceBranch, $targetBranch, $description, $draft) {
            $created = $provider->createPullRequest($fullName, $title, $sourceBranch, $targetBranch, $description, $draft);
            if ($created instanceof PullRequestContent)
                $this->sync->follow($integration, $created->pullRequest, $user);

            return $created;
        }, PullRequestRefusal::notFound('Repository not found'));
    }

    public function markReady(int $workspace, int $user, string $repository, string $number): PullRequestData|PullRequestRefusal
    {
        return $this->inRepository($workspace, $repository, function (PullRequestProvider $provider, string $fullName) use ($workspace, $user, $number) {
            $ready = $provider->markPullRequestReady($fullName, $number);
            if ($ready instanceof PullRequestData)
                $this->record($workspace, $user, $ready, $this->ready, fn (PullRequest $row) => $row->draft = $ready->draft);

            return $ready;
        }, PullRequestRefusal::notFound());
    }

    /**
     * @param ?string $parent The comment answered
     * @param ?string $path   The file of an inline comment
     * @param ?int    $line   Its line in the new version of the file
     */
    public function comment(int $workspace, int $user, string $repository, string $number, string $body, ?string $parent, ?string $path, ?int $line): PullRequestComment|PullRequestRefusal
    {
        return $this->inRepository($workspace, $repository, function (PullRequestProvider $provider, string $fullName) use ($workspace, $user, $number, $body, $parent, $path, $line) {
            $posted = $provider->commentPullRequest($fullName, $number, $body, $parent, $path, $line);
            if ($posted instanceof PullRequestComment)
                $this->countComment($provider, $workspace, $user, $fullName, $number);

            return $posted;
        }, PullRequestRefusal::notFound());
    }

    /**
     * @param string $comment The first comment of the thread
     *
     * @return ?PullRequestRefusal null once done
     */
    public function resolveThread(int $workspace, string $repository, string $number, string $comment, bool $resolved): ?PullRequestRefusal
    {
        return $this->inRepository(
            $workspace,
            $repository,
            fn (PullRequestProvider $provider, string $fullName) => $provider->resolveThread($fullName, $number, $comment, $resolved),
            PullRequestRefusal::notFound(),
        );
    }

    private function countComment(PullRequestProvider $provider, int $workspace, int $user, string $fullName, string $number): void
    {
        if (!$this->findStored($workspace, $fullName, $number))
            return;

        $current = $provider->pullRequest($fullName, $number);
        if ($current)
            $this->record($workspace, $user, $current, $this->commented, fn (PullRequest $row) => $row->comment_count = $current->commentCount);
    }

    // Only the field changed from Tower is stored : the next sync still announces what others changed meanwhile
    /** @param \Closure(PullRequest): mixed $store */
    private function record(int $workspace, int $user, PullRequestData $current, PullRequestChangeDetector $detector, \Closure $store): void
    {
        $row = $this->findStored($workspace, $current->repository, $current->externalId);
        if (!$row)
            return;

        $changes = $detector->detect($row->toState([]), new PullRequestState($current, $row->pipeline_status));
        $store($row);
        $row->save();

        $this->integrationEvents->announce(array_map(
            fn (IntegrationChange $change) => $this->integrationEvents->logPullRequest($row, $change, HistoryService::ORIGIN_USER, $user),
            $changes,
        ));
    }

    private function findStored(int $workspace, string $fullName, string $number): ?PullRequest
    {
        return PullRequest::findWhere(['workspace' => $workspace, 'repository' => $fullName, 'external_id' => $number]);
    }

    /**
     * @return array<string,mixed>
     */
    public function commentPayload(PullRequestComment $comment): array
    {
        return [
            'id' => $comment->id,
            'parent' => $comment->parent,
            'author' => $comment->author,
            'created' => $comment->created,
            'body' => $comment->body,
            'path' => $comment->path,
            'line' => $comment->line,
            'resolved' => $comment->resolved,
        ];
    }

    /**
     * @param bool $unresolved Only the comments of the threads still open
     *
     * @return array<string,mixed>
     */
    public function contentPayload(int $workspace, PullRequestContent $content, bool $unresolved = false): array
    {
        $comments = $unresolved
            ? array_values(array_filter($content->comments, fn (PullRequestComment $comment) => !$comment->resolved))
            : $content->comments;

        return [
            ...$this->summaryPayload($content->pullRequest, $this->storedIds($workspace, $content->pullRequest->repository)),
            'description' => $content->description,
            'files' => null === $content->files ? null : array_map(fn (PullRequestFile $file) => [
                'path' => $file->path,
                'previous_path' => $file->previousPath,
                'status' => $file->status,
                'lines_added' => $file->linesAdded,
                'lines_removed' => $file->linesRemoved,
            ], $content->files),
            'comments' => array_map(fn (PullRequestComment $comment) => $this->commentPayload($comment), $comments),
        ];
    }

    /**
     * @param list<PullRequestData> $pullRequests Of one repository
     *
     * @return list<array<string,mixed>>
     */
    public function searchPayload(int $workspace, array $pullRequests): array
    {
        if ([] === $pullRequests)
            return [];

        $stored = $this->storedIds($workspace, $pullRequests[0]->repository);

        return array_map(fn (PullRequestData $pullRequest) => [
            ...$this->summaryPayload($pullRequest, $stored),
            'comment_count' => $pullRequest->commentCount,
            'reviewers' => array_values(array_map(fn (array $reviewer) => ['name' => $reviewer['name'], 'status' => $reviewer['status']], $pullRequest->reviewers)),
        ], $pullRequests);
    }

    /**
     * @param array<string,int> $stored Stored ids by external id
     *
     * @return array<string,mixed>
     */
    private function summaryPayload(PullRequestData $pullRequest, array $stored): array
    {
        return [
            // null when Tower does not follow it
            'id' => $stored[$pullRequest->externalId] ?? null,
            'number' => $pullRequest->externalId,
            'repository' => $pullRequest->repository,
            'url' => $pullRequest->url,
            'title' => $pullRequest->title,
            'author' => $pullRequest->author,
            'state' => $pullRequest->state,
            'draft' => $pullRequest->draft,
            'source_branch' => $pullRequest->sourceBranch,
            'target_branch' => $pullRequest->targetBranch,
        ];
    }

    /**
     * @return array<string,int> By external id
     */
    private function storedIds(int $workspace, string $repository): array
    {
        $ids = [];
        $rows = PullRequest::select()
            ->where('workspace', $workspace)
            ->where('repository', $repository)
            ->fetch();
        foreach ($rows as $row)
            $ids[$row->external_id] = $row->id;

        return $ids;
    }

    /**
     * @template T
     *
     * @param \Closure(PullRequestProvider, string, Integration): T $read Receives the full name of the repository
     * @param mixed                                $withoutIntegration The answer without Bitbucket integration
     *
     * @return ?T
     */
    private function inRepository(int $workspace, string $repository, \Closure $read, mixed $withoutIntegration = null): mixed
    {
        $integration = $this->integrations->findBitbucket($workspace);
        if (!$integration)
            return $withoutIntegration;

        // Always inside the forge workspace of the integration
        $fullName = $integration->settings['workspace'].'/'.$repository;

        return $read($this->provider($integration), $fullName, $integration);
    }

    // Keeps the sections of a unified diff whose file, before or after, is at this path or under it
    private function onlyPath(string $diff, string $path): string
    {
        $path = trim($path, '/');
        $sections = preg_split('/^(?=diff --git )/m', $diff);

        return implode('', array_filter($sections, function (string $section) use ($path) {
            if (!preg_match('/^diff --git a\/(.+?) b\/(.+?)$/m', $section, $files))
                return false;

            foreach ([$files[1], $files[2]] as $file) {
                if ($file === $path || str_starts_with($file, "{$path}/"))
                    return true;
            }

            return false;
        }));
    }

    protected function provider(Integration $integration): PullRequestProvider
    {
        return $this->integrations->providerFor($integration);
    }
}
