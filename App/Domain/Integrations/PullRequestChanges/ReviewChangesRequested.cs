using App.Domain.Integrations;

namespace App.Domain.Integrations.PullRequestChanges;

public sealed class ReviewChangesRequested : IPullRequestChangeDetector
{
    public IReadOnlyList<IntegrationChange> Detect(PullRequestState before, PullRequestState after) =>
    [
        .. after.PullRequest.Reviewers
            .Where(reviewer => reviewer.Value.Status == PullRequestData.ReviewChangesRequested
                               && before.PullRequest.Reviewers.GetValueOrDefault(reviewer.Key)?.Status
                               != PullRequestData.ReviewChangesRequested)
            .Select(reviewer => new IntegrationChange(
                "pr.review.changes_requested",
                new Dictionary<string, object?> { ["reviewer"] = reviewer.Value.Name }))
    ];
}
