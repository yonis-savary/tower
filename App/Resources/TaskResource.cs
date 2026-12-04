using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("sprint", "jira_issue", "link")]
public sealed class TaskResource : ModelResource<TaskModel>
{
    public override object ToOutput(TaskModel task) => new
    {
        id = task.Id,
        sprint = task.Sprint,
        title = task.Title,
        description = task.Description,
        status = task.Status,
        position = task.Position,
        jira_issue = task.JiraIssue,
        link = task.Link,
    };
}
