<?php

namespace App\Domain\Integrations;

use App\Domain\Integrations\Bitbucket\BitbucketClient;
use App\Domain\Integrations\Bitbucket\BitbucketProvider;
use App\Domain\Integrations\Jira\JiraClient;
use App\Domain\Integrations\Jira\JiraProvider;
use App\Models\Integration;
use App\Models\JiraIssue;
use App\Models\JiraIssueProfile;
use App\Models\JiraProfile;
use App\Models\PullRequest;
use App\Models\PullRequestApprovals;
use App\Models\Task;
use Cube\Data\Database\Query;

use function Cube\decrypt;
use function Cube\encrypt;

class IntegrationService
{
    public const TYPE_BITBUCKET = 'bitbucket';
    public const TYPE_JIRA = 'jira';

    public function findBitbucket(int $workspace): ?Integration
    {
        return Integration::findWhere(['workspace' => $workspace, 'type' => self::TYPE_BITBUCKET]);
    }

    /**
     * @param ?string $token null keeps the current one
     */
    public function saveBitbucket(int $workspace, string $bitbucketWorkspace, string $email, #[\SensitiveParameter] ?string $token): Integration
    {
        $existing = $this->findBitbucket($workspace);
        $integration = $existing ?? new Integration([
            'workspace' => $workspace,
            'type' => self::TYPE_BITBUCKET,
            'created_at' => date('Y-m-d H:i:s'),
        ]);

        $settings = $existing ? $this->settingsOf($existing) : [];

        // Another account or workspace : what is stored describes someone else, and the next run is a new reference
        if ($existing && ($settings['workspace'] !== $bitbucketWorkspace || $settings['email'] !== $email)) {
            $this->forgetPullRequests($integration);
            $integration->last_synced_at = null;
        }

        $integration->settings = json_encode(['workspace' => $bitbucketWorkspace, 'email' => $email], JSON_THROW_ON_ERROR);
        if (null !== $token)
            $integration->credentials = encrypt($token);

        return $integration->save();
    }

    public function findJira(int $workspace): ?Integration
    {
        return Integration::findWhere(['workspace' => $workspace, 'type' => self::TYPE_JIRA]);
    }

    /**
     * @param string  $site  https://<name>.atlassian.net
     * @param ?string $token null keeps the current one
     */
    public function saveJira(int $workspace, string $site, string $email, #[\SensitiveParameter] ?string $token): Integration
    {
        $existing = $this->findJira($workspace);
        $integration = $existing ?? new Integration([
            'workspace' => $workspace,
            'type' => self::TYPE_JIRA,
            'created_at' => date('Y-m-d H:i:s'),
        ]);

        $settings = $existing ? $this->settingsOf($existing) : [];

        // Another account or site : what is stored describes someone else, and the next run is a new reference
        if ($existing && ($settings['site'] !== $site || $settings['email'] !== $email)) {
            // The boards of the profiles are numbered by their site
            $settings['site'] === $site ? $this->forgetIssues($integration) : $this->forgetProfiles($integration);
            $integration->last_synced_at = null;
            $settings = [];
        }

        $integration->settings = json_encode([...$settings, 'site' => $site, 'email' => $email], JSON_THROW_ON_ERROR);
        if (null !== $token)
            $integration->credentials = encrypt($token);

        return $integration->save();
    }

    public function delete(Integration $integration): void
    {
        match ($integration->type) {
            self::TYPE_BITBUCKET => $this->forgetPullRequests($integration),
            self::TYPE_JIRA => $this->forgetProfiles($integration),
        };
        Integration::deleteId($integration->id);
    }

    private function forgetProfiles(Integration $integration): void
    {
        $this->forgetIssues($integration);
        JiraProfile::deleteWhere(['integration' => $integration->id]);
    }

    private function forgetIssues(Integration $integration): void
    {
        $profiles = Query::select('jira_profile')
            ->selectField('id', 'jira_profile')
            ->where('integration', $integration->id, table: 'jira_profile');
        JiraIssueProfile::delete()
            ->whereIn('jira_profile', $profiles)
            ->fetch();
        $issues = Query::select('jira_issue')
            ->selectField('id', 'jira_issue')
            ->where('integration', $integration->id, table: 'jira_issue');
        Task::update()
            ->set('jira_issue', null)
            ->whereIn('jira_issue', $issues)
            ->fetch();
        JiraIssue::update()
            ->set('parent', null)
            ->where('integration', $integration->id)
            ->fetch();
        JiraIssue::deleteWhere(['integration' => $integration->id]);
    }

    private function forgetPullRequests(Integration $integration): void
    {
        $pullRequests = Query::select('pull_request')
            ->selectField('id', 'pull_request')
            ->where('integration', $integration->id, table: 'pull_request');
        PullRequestApprovals::delete()
            ->whereIn('pull_request', $pullRequests)
            ->fetch();
        PullRequest::deleteWhere(['integration' => $integration->id]);
    }

    public function settingsOf(Integration $integration): array
    {
        return json_decode($integration->settings, true) ?? [];
    }

    public function jiraAccountOf(Integration $integration): ?string
    {
        return $this->settingsOf($integration)['account'] ?? null;
    }

    public function jiraProviderFor(Integration $integration): JiraProvider
    {
        $settings = $this->settingsOf($integration);

        return new JiraProvider(new JiraClient($settings['site'], $settings['email'], decrypt($integration->credentials)));
    }

    public function providerFor(Integration $integration): PullRequestProvider
    {
        $settings = $this->settingsOf($integration);

        return new BitbucketProvider(
            new BitbucketClient($settings['email'], decrypt($integration->credentials)),
            $settings['workspace'],
        );
    }

    /**
     * Forgets the pull requests closed for longer than the retention.
     */
    public function purgeClosedPullRequests(IntegrationConfiguration $configuration): void
    {
        $limit = date('Y-m-d H:i:s', strtotime("-{$configuration->closedPullRequestRetentionDays} days"));
        $expired = Query::select('pull_request')
            ->selectField('id', 'pull_request')
            ->where('state', PullRequestData::STATE_OPEN, '<>', 'pull_request')
            ->where('synced_at', $limit, '<', 'pull_request');
        PullRequestApprovals::delete()
            ->whereIn('pull_request', $expired)
            ->fetch();
        PullRequest::delete()
            ->where('state', PullRequestData::STATE_OPEN, '<>')
            ->where('synced_at', $limit, '<')
            ->fetch();
    }
}
