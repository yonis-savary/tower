using App.Domain.Integrations;

namespace App.Domain.Integrations.PullRequestChanges;

public sealed class Retargeted : IPullRequestChangeDetector
{
    public IReadOnlyList<IntegrationChange> Detect(PullRequestState before, PullRequestState after) =>
        before.PullRequest.TargetBranch != after.PullRequest.TargetBranch
            ?
            [
                new IntegrationChange(
                    "pr.retargeted",
                    new Dictionary<string, object?>
                    {
                        ["from"] = before.PullRequest.TargetBranch,
                        ["to"] = after.PullRequest.TargetBranch,
                    })
            ]
            : [];
}
