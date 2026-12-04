namespace App.Models;

public partial class NotificationRule
{
    public IReadOnlyList<string> ListenPatterns => Listen is IEnumerable<object?> patterns ? [.. patterns.OfType<string>()] : [];
}
