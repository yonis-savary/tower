namespace App.Models;

public partial class LiveHandler
{
    public IReadOnlyList<string> ListenPatterns => Listen is IEnumerable<object?> patterns ? [.. patterns.OfType<string>()] : [];
}
