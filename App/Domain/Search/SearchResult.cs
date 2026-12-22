namespace App.Domain.Search;

// `Done`: a closed merge request, a finished issue or task, an archived page. `Url` is the external link of a merge
// request or an issue
public sealed record SearchResult(string Type, long Id, string Title, string? Detail, string? Url, bool Done)
{
    public object ToOutput() =>
        new
        {
            type = Type,
            id = Id,
            title = Title,
            detail = Detail,
            url = Url,
            done = Done,
        };
}
