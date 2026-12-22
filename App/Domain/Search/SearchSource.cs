using Cube.Data.Models;
using Cube.Data.Sql;

namespace App.Domain.Search;

// A kind of thing the search finds, discovered at startup
public interface ISearchSource
{
    string Type { get; }

    // Where its results come in the answer, the lowest first
    int Position { get; }

    // The section of the workspace showing it: a hidden section is not searched. Null: always searched
    string? Section { get; }


    Task<IReadOnlyList<SearchResult>> Search(long workspace, string text, int limit);
}

public abstract class SearchSource<TModel> : ISearchSource where TModel : Model<TModel>, IModelDescriptor, new()
{
    public abstract string Type { get; }

    public abstract int Position { get; }

    public abstract string? Section { get; }


    // `pattern` is ready for LIKE
    protected abstract Query<TModel> Matching(long workspace, string pattern);


    // Null: this source has nothing that can be done
    protected abstract Query<TModel>? RestrictToDone(Query<TModel> query, bool done);


    protected abstract SearchResult ToResult(TModel model);


    // The unfinished ones first, the most recent first
    public async Task<IReadOnlyList<SearchResult>> Search(long workspace, string text, int limit)
    {
        var pattern = $"%{Query.EscapeLike(text)}%";
        var results = new List<SearchResult>();
        foreach (var done in new[] { false, true })
        {
            var remaining = limit - results.Count;
            if (remaining <= 0)
                break;

            if (RestrictToDone(Matching(workspace, pattern), done) is not { } query)
                continue;

            var models = await query
                .Order("id", "DESC")
                .WithLimit(remaining)
                .FetchAsync();
            results.AddRange(models.Select(ToResult));
        }

        return results;
    }
}
