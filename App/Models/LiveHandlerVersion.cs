namespace App.Models;

public partial class LiveHandlerVersion
{
    public IReadOnlyList<string> ListenPatterns => Listen is IEnumerable<object?> patterns ? [.. patterns.OfType<string>()] : [];
}
