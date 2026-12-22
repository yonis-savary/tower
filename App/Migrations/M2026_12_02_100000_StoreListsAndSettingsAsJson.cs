using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

// Documents a member writes (history details, live handler settings and next events) stay text: a JSON column reorders their keys and reads {} back as []
public sealed class M2026_12_02_100000_StoreListsAndSettingsAsJson : Migration
{
    static readonly (string Table, string Column, bool Nullable, int? Length)[] Columns =
    [
        ("access_key", "listen", false, 1000),
        ("beacon", "receive_workspace", true, 2500),
        ("doc_page", "tags", false, 1000),
        ("doc_page_version", "tags", false, 1000),
        ("integration", "settings", false, null),
        ("jira_profile", "columns", false, null),
        ("jira_profile", "done_statuses", false, null),
        ("live_handler", "listen", false, 2500),
        ("live_handler_version", "listen", false, 2500),
        ("notification_rule", "listen", false, 2500),
        ("webhook", "events", false, 2500),
        ("workspace", "sections", true, 255),
    ];

    public override string Name => "2026_12_02_10_00_00_StoreListsAndSettingsAsJson.php";

    public override void Up(Plan plan, Database database)
    {
        foreach (var (table, column, nullable, _) in Columns)
            plan.AlterColumn(table, column, ModelField.Json(column).Nullable(nullable));
    }

    public override void Down(Plan plan, Database database)
    {
        foreach (var (table, column, nullable, length) in Columns)
            plan.AlterColumn(table, column, ModelField.String(column, length).Nullable(nullable));

        plan.AlterColumn("access_key", "listen", ModelField.String("listen", 1000)
            .NotNull()
            .Default("[\"*\"]"));
    }
}
