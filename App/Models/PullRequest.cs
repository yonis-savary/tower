using App.Domain.Integrations;

namespace App.Models;

public partial class PullRequest
{
    public PullRequestState ToState(IReadOnlyDictionary<string, PullRequestReviewer> reviewers) =>
        new(
            new PullRequestData(
                ExternalId,
                Repository,
                Title,
                Author,
                State,
                Draft,
                SourceBranch,
                TargetBranch,
                SourceCommit,
                Url,
                CommentCount,
                reviewers),
            PipelineStatus);
}
