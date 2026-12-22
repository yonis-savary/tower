namespace App.Models;

public partial class DocPage
{
    public IReadOnlyList<string> TagList => Strings(Tags);

    public bool IsArchived => ArchivedAt is not null;


    internal static IReadOnlyList<string> Strings(object? tags) =>
        tags switch
        {
            IEnumerable<object?> values => [.. values.OfType<string>()],
            string json => System.Text.Json.JsonSerializer.Deserialize<List<string>>(json) ?? [],
            _ => [],
        };
}
