<?php

namespace App\Domain\Integrations;

/**
 * What a forge driver must answer. Failures are thrown : a sync must not change anything then.
 */
interface PullRequestProvider
{
    /**
     * @return list<PullRequestData> The open pull requests of the account behind this integration
     */
    public function openPullRequests(): array;

    /**
     * @return ?PullRequestData null when it does not exist anymore
     */
    public function pullRequest(string $repository, string $externalId): ?PullRequestData;

    /**
     * @return ?PullRequestContent null when it does not exist anymore
     */
    public function pullRequestContent(string $repository, string $externalId): ?PullRequestContent;

    /**
     * Any pull request of a repository the account can read, not only the followed ones.
     *
     * @param ?string $branch Its source branch
     * @param string  $state  One of PullRequestData::STATES
     *
     * @return ?list<PullRequestData> The most recently updated first, null when the repository is unknown
     */
    public function searchPullRequests(string $repository, ?string $branch, string $state, int $limit): ?array;

    /**
     * @return ?string Its unified diff, from the point where its source branch left the target one, null when it does not exist
     */
    public function pullRequestDiff(string $repository, string $externalId): ?string;

    /**
     * @param ?string $targetBranch null for the main branch of the repository
     *
     * @return PullRequestContent|PullRequestRefusal The opened pull request, or why the forge refused it
     */
    public function createPullRequest(string $repository, string $title, string $sourceBranch, ?string $targetBranch, string $description, bool $draft): PullRequestContent|PullRequestRefusal;

    /**
     * @return PullRequestData|PullRequestRefusal The pull request out of draft, or why the forge refused it
     */
    public function markPullRequestReady(string $repository, string $externalId): PullRequestData|PullRequestRefusal;

    /**
     * @param ?string $parent The comment answered, its thread then gives the file and the line
     * @param ?string $path   The file of an inline comment, null for a general comment
     * @param ?int    $line   Its line in the new version of the file, null for the whole file
     *
     * @return PullRequestComment|PullRequestRefusal The posted comment, or why the forge refused it
     */
    public function commentPullRequest(string $repository, string $externalId, string $body, ?string $parent, ?string $path, ?int $line): PullRequestComment|PullRequestRefusal;

    /**
     * @param string $comment The first comment of the thread
     *
     * @return ?PullRequestRefusal null once the thread is resolved or reopened
     */
    public function resolveThread(string $repository, string $externalId, string $comment, bool $resolved): ?PullRequestRefusal;

    /**
     * @return string One of PullRequestData::PIPELINE_*
     */
    public function pipelineStatus(string $repository, string $externalId): string;
}
