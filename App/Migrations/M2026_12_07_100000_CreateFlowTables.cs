using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_12_07_100000_CreateFlowTables : Migration
{
    public override string Name => "2026_12_07_10_00_00_CreateFlowTables.php";

    public override void Up(Plan plan, Database database)
    {
        plan.Create("flow", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.Integer("user")
                .NotNull()
                .References("user", "id"),
            ModelField.String("name", 100).NotNull(),
            ModelField.String("graph").NotNull(),
            ModelField.Json("listen").NotNull(),
            ModelField.Boolean("enabled").NotNull(),
            ModelField.Datetime("created_at").NotNull(),
            ModelField.Datetime("updated_at").NotNull(),
        ]);

        // The webhook triggers of the flows, by the key of their URL: derived from the graph on every save
        plan.Create("flow_hook", [
            ModelField.Id(),
            ModelField.Integer("flow")
                .NotNull()
                .References("flow", "id"),
            ModelField.String("node", 100).NotNull(),
            ModelField.String("key", 64)
                .NotNull()
                .Unique(),
        ]);

        plan.Create("flow_run", [
            ModelField.Id(),
            ModelField.Integer("flow")
                .NotNull()
                .References("flow", "id"),
            // No foreign key: the history purge and the run purge run in no given order
            ModelField.Integer("history"),
            ModelField.String("event", 100).NotNull(),
            ModelField.Boolean("manual").NotNull(),
            ModelField.String("status", 20).NotNull(),
            ModelField.String("steps").NotNull(),
            ModelField.Integer("duration_ms").NotNull(),
            ModelField.Datetime("created_at").NotNull(),
        ]);
    }

    public override void Down(Plan plan, Database database)
    {
        plan.DropTable("flow_run");
        plan.DropTable("flow_hook");
        plan.DropTable("flow");
    }
}
