namespace App.Domain.Integrations;

public interface IPullRequestChangeDetector
{
    IReadOnlyList<IntegrationChange> Detect(PullRequestState before, PullRequestState after);
}
