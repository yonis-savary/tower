namespace App.Models;

public partial class AccessKey
{
    public IReadOnlyList<string> ListenPatterns =>
        Listen is IEnumerable<object?> patterns ? [.. patterns.OfType<string>()] : [];
}
