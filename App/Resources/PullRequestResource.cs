using App.Models;
using Cube.Data.Models;

namespace App.Resources;

public sealed class PullRequestResource : ModelResource<PullRequest>
{
    public override object ToOutput(PullRequest pullRequest) =>
        new
        {
            id = pullRequest.Id,
            // The id the forge shows (#12), unique in its repository only
            number = pullRequest.ExternalId,
            repository = pullRequest.Repository,
            title = pullRequest.Title,
            author = pullRequest.Author,
            state = pullRequest.State,
            draft = pullRequest.Draft,
            source_branch = pullRequest.SourceBranch,
            target_branch = pullRequest.TargetBranch,
            url = pullRequest.Url,
            comment_count = pullRequest.CommentCount,
            pipeline_status = pullRequest.PipelineStatus,
            synced_at = pullRequest.SyncedAt,
        };
}
