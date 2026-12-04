using App.Domain.Integrations;

namespace App.Domain.Integrations.PullRequestChanges;

public sealed class Ready : IPullRequestChangeDetector
{
    public IReadOnlyList<IntegrationChange> Detect(PullRequestState before, PullRequestState after) =>
        before.PullRequest.Draft && !after.PullRequest.Draft ? [new IntegrationChange("pr.ready")] : [];
}
