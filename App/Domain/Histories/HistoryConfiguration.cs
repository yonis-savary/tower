using Cube.Env.Configuration;

namespace App.Domain.Histories;

public sealed class HistoryConfiguration(int retentionDays = 31) : ConfigurationElement<HistoryConfiguration>
{
    public int RetentionDays { get; } = retentionDays;
}
