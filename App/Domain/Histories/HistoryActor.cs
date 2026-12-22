using Cube.Core;

namespace App.Domain.Histories;

public sealed class HistoryActor(string origin = HistoryService.OriginUser, string? tokenName = null)
    : Component<HistoryActor>
{
    public string Origin { get; } = origin;

    public string? TokenName { get; } = tokenName;
}
