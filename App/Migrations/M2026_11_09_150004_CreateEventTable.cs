using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_09_150004_CreateEventTable : Migration
{
    public override string Name => "2026_11_09_15_00_04_CreateEventTable.php";

    public override void Up(Plan plan, Database database) =>
        plan.Create("event", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.String("type", 100).NotNull(),
            ModelField.String("origin", 20).NotNull(),
            ModelField.String("payload").NotNull(),
            ModelField.Datetime("created_at").NotNull(),
        ]);

    public override void Down(Plan plan, Database database) => plan.DropTable("event");
}
