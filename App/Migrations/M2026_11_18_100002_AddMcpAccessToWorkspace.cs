using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_18_100002_AddMcpAccessToWorkspace : Migration
{
    public override string Name => "2026_11_18_10_00_02_AddMcpAccessToWorkspace.php";

    public override void Up(Plan plan, Database database) => plan.AddColumn("workspace", ModelField.String("mcp_access", 10)
        .NotNull()
        .Default("read"));

    public override void Down(Plan plan, Database database) => plan.DropColumn("workspace", "mcp_access");
}
