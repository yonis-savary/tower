using App.Domain.Integrations.Jira;

namespace App.Models;

public partial class JiraProfile
{
    // As stored: [{name, statuses: [ids]}]
    public IReadOnlyList<JiraColumn> ColumnList =>
        Columns is IEnumerable<object?> columns
            ?
            [
                .. columns.OfType<IReadOnlyDictionary<string, object?>>()
                    .Select(column => new JiraColumn(
                        column.GetValueOrDefault("name")?.ToString() ?? "",
                        Strings(column.GetValueOrDefault("statuses"))))
            ]
            : [];

    public IReadOnlyList<string> DoneStatusList => Strings(DoneStatuses);


    public void StoreColumns(IReadOnlyList<JiraColumn> columns) =>
        Columns = columns.Select(column => (object?)new Dictionary<string, object?>
            {
                ["name"] = column.Name,
                ["statuses"] = column.StatusIds.Cast<object?>().ToList(),
            })
            .ToList();


    static List<string> Strings(object? values) =>
        values is IEnumerable<object?> list
            ? [.. list.Where(value => value is not null).Select(value => value!.ToString()!)]
            : [];
}
