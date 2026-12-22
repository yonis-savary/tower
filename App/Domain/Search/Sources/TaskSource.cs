using App.Domain.Tasks;
using Cube.Data.Sql;

namespace App.Domain.Search.Sources;

public sealed class TaskSource : SearchSource<TaskModel>
{
    static readonly List<object?> Finished = [TaskService.StatusDone, TaskService.StatusCancelled];

    public override string Type => "task";

    public override int Position => 30;

    public override string? Section => "tasks";


    protected override Query<TaskModel> Matching(long workspace, string pattern) =>
        TaskModel.Select()
            .Where("workspace", workspace)
            .WhereGroup(query => query
                .Where("title", pattern, "LIKE")
                .Or()
                .Where("description", pattern, "LIKE"));


    protected override Query<TaskModel>? RestrictToDone(Query<TaskModel> query, bool done) =>
        query.Where("status", Finished, done ? "=" : "<>");


    protected override SearchResult ToResult(TaskModel model) =>
        new(Type, model.Id, model.Title, model.Status, null, Finished.Contains(model.Status));
}
