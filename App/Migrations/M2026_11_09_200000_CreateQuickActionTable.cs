using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_09_200000_CreateQuickActionTable : Migration
{
    public override string Name => "2026_11_09_20_00_00_CreateQuickActionTable.php";

    public override void Up(Plan plan, Database database) =>
        plan.Create("quick_action", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.String("name", 100).NotNull(),
            ModelField.String("type", 100).NotNull(),
            ModelField.String("payload").NotNull(),
            ModelField.Datetime("created_at").NotNull(),
        ]);

    public override void Down(Plan plan, Database database) => plan.DropTable("quick_action");
}
