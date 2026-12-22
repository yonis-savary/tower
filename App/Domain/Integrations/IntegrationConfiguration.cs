using Cube.Env.Configuration;

namespace App.Domain.Integrations;

public sealed class IntegrationConfiguration(int closedPullRequestRetentionDays = 30)
    : ConfigurationElement<IntegrationConfiguration>
{
    public int ClosedPullRequestRetentionDays { get; } = closedPullRequestRetentionDays;
}
