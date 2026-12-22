using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_18_140000_CreateSprintLinkTable : Migration
{
    public override string Name => "2026_11_18_14_00_00_CreateSprintLinkTable.php";

    public override void Up(Plan plan, Database database) =>
        plan.Create("sprint_link", [
            ModelField.Id(),
            ModelField.Integer("sprint")
                .NotNull()
                .References("sprint", "id"),
            ModelField.String("label", 100),
            ModelField.String("url", 2000).NotNull(),
            ModelField.Datetime("created_at").NotNull(),
        ]);

    public override void Down(Plan plan, Database database) => plan.DropTable("sprint_link");
}
