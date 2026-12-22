using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_09_150003_CreateTaskTable : Migration
{
    public override string Name => "2026_11_09_15_00_03_CreateTaskTable.php";

    public override void Up(Plan plan, Database database) =>
        plan.Create("task", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.String("title", 255).NotNull(),
            ModelField.String("color", 7),
            ModelField.Datetime("done_at"),
            ModelField.Datetime("created_at").NotNull(),
            ModelField.Datetime("updated_at").NotNull(),
        ]);

    public override void Down(Plan plan, Database database) => plan.DropTable("task");
}
