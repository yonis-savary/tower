using App.Models;
using Cube.Data.Sql;

namespace App.Domain.Search.Sources;

public sealed class QuickActionSource : SearchSource<QuickAction>
{
    public override string Type => "quick_action";

    public override int Position => 50;

    public override string? Section => null;


    protected override Query<QuickAction> Matching(long workspace, string pattern) =>
        QuickAction.Select()
            .Where("workspace", workspace)
            .WhereGroup(query => query
                .Where("name", pattern, "LIKE")
                .Or()
                .Where("type", pattern, "LIKE")
                .Or()
                .Where("description", pattern, "LIKE"));


    // A quick action is never done
    protected override Query<QuickAction>? RestrictToDone(Query<QuickAction> query, bool done) => done ? null : query;


    protected override SearchResult ToResult(QuickAction model) =>
        new(Type, model.Id, model.Name, model.Type, null, false);
}
