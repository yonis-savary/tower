using App.Models;
using Cube.Data.Sql;

namespace App.Domain.Search.Sources;

public sealed class DocPageSource : SearchSource<DocPage>
{
    public override string Type => "doc_page";

    public override int Position => 60;

    public override string? Section => "documentation";


    protected override Query<DocPage> Matching(long workspace, string pattern) =>
        DocPage.Select()
            .Where("workspace", workspace)
            .WhereGroup(query => query
                .Where("title", pattern, "LIKE")
                .Or()
                .Where("content", pattern, "LIKE"));


    protected override Query<DocPage>? RestrictToDone(Query<DocPage> query, bool done) =>
        query.Where("archived_at", null, done ? "<>" : "=");


    protected override SearchResult ToResult(DocPage model) =>
        new(Type, model.Id, model.Title, null, null, model.IsArchived);
}
