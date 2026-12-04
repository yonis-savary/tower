using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_10_120000_AddAssigneeToJiraIssue : Migration
{
    public override string Name => "2026_11_10_12_00_00_AddAssigneeToJiraIssue.php";

    public override void Up(Plan plan, Database database)
    {
        plan.AddColumn("jira_issue", ModelField.String("assignee_id", 128));
        plan.AddColumn("jira_issue", ModelField.String("assignee_name", 255));
        plan.AddColumn("jira_issue", ModelField.String("assignee_avatar", 500));
    }

    public override void Down(Plan plan, Database database)
    {
        plan.DropColumn("jira_issue", "assignee_avatar");
        plan.DropColumn("jira_issue", "assignee_name");
        plan.DropColumn("jira_issue", "assignee_id");
    }
}
