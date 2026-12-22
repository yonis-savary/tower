using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_12_17_100000_CreateDiagramTables : Migration
{
    public override void Up(Plan plan, Database database)
    {
        plan.Create("diagram", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.String("title", 255).NotNull(),
            ModelField.String("content").NotNull(),
            ModelField.Integer("version").NotNull(),
            ModelField.Integer("created_by")
                .NotNull()
                .References("user", "id"),
            ModelField.Integer("updated_by")
                .NotNull()
                .References("user", "id"),
            ModelField.Datetime("created_at").NotNull(),
            ModelField.Datetime("updated_at").NotNull(),
        ]);

        plan.Create("diagram_version", [
            ModelField.Id(),
            ModelField.Integer("diagram")
                .NotNull()
                .References("diagram", "id"),
            ModelField.Integer("version").NotNull(),
            ModelField.String("title", 255).NotNull(),
            ModelField.String("content").NotNull(),
            ModelField.Integer("user")
                .NotNull()
                .References("user", "id"),
            ModelField.String("token", 100),
            ModelField.Datetime("created_at").NotNull(),
        ]);
        plan.AddUniqueIndex("diagram_version", "diagram", "version");
    }

    public override void Down(Plan plan, Database database)
    {
        plan.DropTable("diagram_version");
        plan.DropTable("diagram");
    }
}
