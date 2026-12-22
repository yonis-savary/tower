using App.Domain.Integrations;

namespace App.Domain.Integrations.PullRequestChanges;

public sealed class PipelineSucceeded : IPullRequestChangeDetector
{
    public IReadOnlyList<IntegrationChange> Detect(PullRequestState before, PullRequestState after) =>
        after.Pipeline == PullRequestData.PipelineSuccess && before.Pipeline != after.Pipeline
            ?
            [
                new IntegrationChange(
                    "pr.pipeline.succeeded",
                    new Dictionary<string, object?>
                    {
                        ["from"] = before.Pipeline,
                        ["to"] = after.Pipeline,
                    })
            ]
            : [];
}
