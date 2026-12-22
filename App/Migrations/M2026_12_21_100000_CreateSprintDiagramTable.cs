using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_12_21_100000_CreateSprintDiagramTable : Migration
{
    public override void Up(Plan plan, Database database)
    {
        plan.Create("sprint_diagram", [
            ModelField.Id(),
            ModelField.Integer("sprint")
                .NotNull()
                .References("sprint", "id"),
            ModelField.Integer("diagram")
                .NotNull()
                .References("diagram", "id"),
            ModelField.Datetime("created_at").NotNull(),
        ]);
        plan.AddUniqueIndex("sprint_diagram", "sprint", "diagram");
    }

    public override void Down(Plan plan, Database database) => plan.DropTable("sprint_diagram");
}
