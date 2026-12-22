using App.Domain.Integrations;
using App.Models;
using Cube.Data.Sql;

namespace App.Domain.Search.Sources;

public sealed class PullRequestSource : SearchSource<PullRequest>
{
    public override string Type => "merge_request";

    public override int Position => 10;

    public override string? Section => "merge_requests";


    protected override Query<PullRequest> Matching(long workspace, string pattern) =>
        PullRequest.Select()
            .Where("workspace", workspace)
            .WhereGroup(query => query
                .Where("title", pattern, "LIKE")
                .Or()
                .Where("repository", pattern, "LIKE")
                .Or()
                .Where("source_branch", pattern, "LIKE"));


    protected override Query<PullRequest>? RestrictToDone(Query<PullRequest> query, bool done) =>
        query.Where("state", PullRequestData.StateOpen, done ? "<>" : "=");


    protected override SearchResult ToResult(PullRequest model) =>
        new(
            Type,
            model.Id,
            model.Title,
            $"{model.Repository} · {model.SourceBranch}",
            model.Url,
            model.State != PullRequestData.StateOpen);
}
