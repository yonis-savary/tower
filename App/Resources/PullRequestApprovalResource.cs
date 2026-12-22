using App.Models;
using Cube.Data.Models;

namespace App.Resources;

public sealed class PullRequestApprovalResource : ModelResource<PullRequestApprovals>
{
    public override object ToOutput(PullRequestApprovals approval) =>
        new
        {
            pull_request = approval.PullRequest,
            display_name = approval.DisplayName,
            status = approval.Status,
        };
}
