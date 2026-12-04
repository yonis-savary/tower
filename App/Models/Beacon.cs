namespace App.Models;

public partial class Beacon
{
    public bool IsExpired => ExpiredAt is not null || ExpiresAt <= DateTime.UtcNow;

    public IReadOnlyList<string> ReceiveWorkspacePatterns => ReceiveWorkspace is IEnumerable<object?> patterns ? [.. patterns.OfType<string>()] : [];
}
