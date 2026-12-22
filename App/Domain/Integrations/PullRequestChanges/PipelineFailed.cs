using App.Domain.Integrations;

namespace App.Domain.Integrations.PullRequestChanges;

public sealed class PipelineFailed : IPullRequestChangeDetector
{
    public IReadOnlyList<IntegrationChange> Detect(PullRequestState before, PullRequestState after) =>
        after.Pipeline == PullRequestData.PipelineFailed && before.Pipeline != after.Pipeline
            ?
            [
                new IntegrationChange(
                    "pr.pipeline.failed",
                    new Dictionary<string, object?>
                    {
                        ["from"] = before.Pipeline,
                        ["to"] = after.Pipeline,
                    })
            ]
            : [];
}
