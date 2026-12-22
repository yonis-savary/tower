using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_10_100000_CreateJiraIssueTable : Migration
{
    public override string Name => "2026_11_10_10_00_00_CreateJiraIssueTable.php";

    public override void Up(Plan plan, Database database)
    {
        plan.Create("jira_issue", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.Integer("integration")
                .NotNull()
                .References("integration", "id"),
            ModelField.String("external_id", 64).NotNull(),
            ModelField.String("issue_key", 64).NotNull(),
            ModelField.String("summary", 500).NotNull(),
            ModelField.String("url", 500).NotNull(),
            ModelField.String("project", 255).NotNull(),
            ModelField.String("issue_type", 100).NotNull(),
            ModelField.String("priority", 100),
            ModelField.String("status_id", 64).NotNull(),
            ModelField.String("status", 100).NotNull(),
            ModelField.String("status_category", 20).NotNull(),
            ModelField.String("sprint_id", 64),
            ModelField.String("sprint_name", 255),
            ModelField.String("sprint_state", 20),
            ModelField.Boolean("tracked").NotNull(),
            ModelField.Datetime("synced_at").NotNull(),
        ]);
        plan.AddUniqueIndex("jira_issue", "integration", "external_id");

        plan.AddColumn("task", ModelField.Integer("jira_issue").References("jira_issue", "id"));
    }

    public override void Down(Plan plan, Database database)
    {
        plan.DropConstraint("task", "task_ibfk_3");
        plan.DropColumn("task", "jira_issue");
        plan.DropTable("jira_issue");
    }
}
