using App.Domain.Integrations;

namespace App.Domain.Integrations.PullRequestChanges;

public sealed class Commented : IPullRequestChangeDetector
{
    public IReadOnlyList<IntegrationChange> Detect(PullRequestState before, PullRequestState after)
    {
        var from = before.PullRequest.CommentCount;
        var to = after.PullRequest.CommentCount;

        return to > from
            ?
            [
                new IntegrationChange(
                    "pr.commented",
                    new Dictionary<string, object?>
                    {
                        ["count"] = to - from,
                        ["from"] = from,
                        ["to"] = to,
                    })
            ]
            : [];
    }
}
