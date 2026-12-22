using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("name", "board_name", "jql")]
public sealed class JiraProfileResource : ModelResource<JiraProfile>
{
    public override object ToOutput(JiraProfile profile) =>
        new
        {
            id = profile.Id,
            name = profile.Name,
            board = profile.Board,
            board_name = profile.BoardName,
            jql = profile.Jql,
            // The columns of the board in their order, with the ids of their statuses: the last one is its "done"
            columns = profile.ColumnList.Select(column => new
                {
                    name = column.Name,
                    statuses = column.StatusIds,
                })
                .ToList(),
        };
}
