using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_09_150001_CreateWorkspaceTable : Migration
{
    public override string Name => "2026_11_09_15_00_01_CreateWorkspaceTable.php";

    public override void Up(Plan plan, Database database) =>
        plan.Create("workspace", [
            ModelField.Id(),
            ModelField.String("name", 100).NotNull(),
            ModelField.String("accent_color", 7),
            ModelField.Integer("author")
                .NotNull()
                .References("user", "id"),
        ]);

    public override void Down(Plan plan, Database database) => plan.DropTable("workspace");
}
