using App.Domain.Integrations;

namespace App.Domain.Integrations.PullRequestChanges;

public sealed class Pushed : IPullRequestChangeDetector
{
    public IReadOnlyList<IntegrationChange> Detect(PullRequestState before, PullRequestState after) =>
        before.PullRequest.SourceCommit != after.PullRequest.SourceCommit
            ?
            [
                new IntegrationChange(
                    "pr.pushed",
                    new Dictionary<string, object?>
                    {
                        ["branch"] = after.PullRequest.SourceBranch,
                        ["from"] = before.PullRequest.SourceCommit,
                        ["to"] = after.PullRequest.SourceCommit,
                    })
            ]
            : [];
}
