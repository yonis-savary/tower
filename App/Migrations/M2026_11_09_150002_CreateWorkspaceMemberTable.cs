using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_09_150002_CreateWorkspaceMemberTable : Migration
{
    public override string Name => "2026_11_09_15_00_02_CreateWorkspaceMemberTable.php";

    public override void Up(Plan plan, Database database)
    {
        plan.Create("workspace_member", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.Integer("user")
                .NotNull()
                .References("user", "id"),
        ]);

        plan.AddUniqueIndex("workspace_member", "workspace", "user");
    }

    public override void Down(Plan plan, Database database) => plan.DropTable("workspace_member");
}
