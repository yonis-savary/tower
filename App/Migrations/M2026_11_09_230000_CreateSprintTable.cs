using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_09_230000_CreateSprintTable : Migration
{
    public override string Name => "2026_11_09_23_00_00_CreateSprintTable.php";

    public override void Up(Plan plan, Database database) =>
        plan.Create("sprint", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.String("name", 100).NotNull(),
            ModelField.String("state", 20).NotNull(),
            ModelField.Datetime("opened_at"),
            ModelField.Datetime("closed_at"),
            ModelField.Datetime("created_at").NotNull(),
        ]);

    public override void Down(Plan plan, Database database) => plan.DropTable("sprint");
}
