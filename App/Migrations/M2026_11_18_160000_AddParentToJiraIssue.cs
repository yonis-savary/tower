using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_18_160000_AddParentToJiraIssue : Migration
{
    public override string Name => "2026_11_18_16_00_00_AddParentToJiraIssue.php";

    public override void Up(Plan plan, Database database) => plan.AddColumn("jira_issue", ModelField.Integer("parent").References("jira_issue", "id"));

    public override void Down(Plan plan, Database database)
    {
        // MySQL refuses to drop a column a foreign key still uses
        plan.DropConstraint("jira_issue", "jira_issue_ibfk_3");
        plan.DropColumn("jira_issue", "parent");
    }
}
