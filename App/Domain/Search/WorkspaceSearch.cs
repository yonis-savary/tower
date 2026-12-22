using App.Domain.Workspaces;
using App.Models;
using Cube.Data;

namespace App.Domain.Search;

public sealed class WorkspaceSearch
{
    public const int LimitPerType = 5;

    Bunch<ISearchSource>? sources;


    public async Task<IReadOnlyList<SearchResult>> Search(Workspace workspace, string text)
    {
        var sections = WorkspaceService.SectionsOf(workspace);
        sources ??= Bunch.FromImplements<ISearchSource>();

        var results = new List<SearchResult>();
        foreach (var source in sources.Where(source => source.Section is null || sections.Contains(source.Section))
                     .OrderBy(source => source.Position))
            results.AddRange(await source.Search(workspace.Id, text, LimitPerType));

        return results;
    }
}
