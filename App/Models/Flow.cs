namespace App.Models;

public partial class Flow
{
    public IReadOnlyList<string> ListenPatterns =>
        Listen is IEnumerable<object?> patterns ? [.. patterns.OfType<string>()] : [];
}
