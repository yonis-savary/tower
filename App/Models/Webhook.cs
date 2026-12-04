namespace App.Models;

public partial class Webhook
{
    public IReadOnlyList<string> EventTypes => Events is IEnumerable<object?> types ? [.. types.OfType<string>()] : [];
}
