using App.Domain.Integrations;

namespace App.Domain.Integrations.PullRequestChanges;

public sealed class ReviewApproved : IPullRequestChangeDetector
{
    public IReadOnlyList<IntegrationChange> Detect(PullRequestState before, PullRequestState after) =>
    [
        .. after.PullRequest.Reviewers
            .Where(reviewer => reviewer.Value.Status == PullRequestData.ReviewApproved
                               && before.PullRequest.Reviewers.GetValueOrDefault(reviewer.Key)?.Status
                               != PullRequestData.ReviewApproved)
            .Select(reviewer => new IntegrationChange(
                "pr.review.approved",
                new Dictionary<string, object?> { ["reviewer"] = reviewer.Value.Name }))
    ];
}
