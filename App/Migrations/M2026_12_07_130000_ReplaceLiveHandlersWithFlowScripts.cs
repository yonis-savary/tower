using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;
using Cube.Data.Sql.Migrations.Plans;

namespace App.Migrations;

// The script blocks of the flows replace the live handlers, and read the workspace with a token of their run. Down
// gives the tables back empty
public sealed class M2026_12_07_130000_ReplaceLiveHandlersWithFlowScripts : Migration
{
    public override string Name => "2026_12_07_13_00_00_ReplaceLiveHandlersWithFlowScripts.php";

    public override void Up(Plan plan, Database database)
    {
        database.Exec("DELETE FROM api_token WHERE live_handler IS NOT NULL");
        // MySQL refuses to drop a column a foreign key still uses; SQLite drops the key with the column
        if (plan is MySqlPlan)
            plan.DropConstraint("api_token", "api_token_ibfk_3");
        plan.DropColumn("api_token", "live_handler");
        plan.AddColumn("api_token", ModelField.Integer("flow")
            .Nullable()
            .References("flow", "id"));

        plan.DropTable("live_handler_run");
        plan.DropTable("live_handler_version");
        plan.DropTable("live_handler");
    }

    public override void Down(Plan plan, Database database)
    {
        database.Exec("DELETE FROM api_token WHERE flow IS NOT NULL");
        if (plan is MySqlPlan)
            plan.DropConstraint("api_token", "api_token_ibfk_3");
        plan.DropColumn("api_token", "flow");

        plan.Create("live_handler", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.Integer("user")
                .NotNull()
                .References("user", "id"),
            ModelField.String("name", 100).NotNull(),
            ModelField.Integer("position").NotNull(),
            ModelField.String("language", 10).NotNull(),
            ModelField.String("source").NotNull(),
            ModelField.String("config").NotNull(),
            ModelField.String("listen", 2500).NotNull(),
            ModelField.Boolean("enabled").NotNull(),
            ModelField.Integer("version").NotNull(),
            ModelField.Datetime("created_at").NotNull(),
            ModelField.Datetime("updated_at").NotNull(),
        ]);

        plan.Create("live_handler_version", [
            ModelField.Id(),
            ModelField.Integer("live_handler")
                .NotNull()
                .References("live_handler", "id"),
            ModelField.Integer("version").NotNull(),
            ModelField.String("name", 100).NotNull(),
            ModelField.String("language", 10).NotNull(),
            ModelField.String("source").NotNull(),
            ModelField.String("config").NotNull(),
            ModelField.String("listen", 2500).NotNull(),
            ModelField.Integer("user")
                .NotNull()
                .References("user", "id"),
            ModelField.String("origin", 20).NotNull(),
            ModelField.Datetime("created_at").NotNull(),
        ]);

        plan.Create("live_handler_run", [
            ModelField.Id(),
            ModelField.Integer("live_handler")
                .NotNull()
                .References("live_handler", "id"),
            ModelField.Integer("version").NotNull(),
            ModelField.Integer("history"),
            ModelField.String("event", 100).NotNull(),
            ModelField.Boolean("manual").NotNull(),
            ModelField.String("status", 20).NotNull(),
            ModelField.Integer("exit_code"),
            ModelField.String("output"),
            ModelField.String("errors"),
            ModelField.String("next"),
            ModelField.Integer("duration_ms"),
            ModelField.Datetime("created_at").NotNull(),
        ]);

        plan.AddColumn("api_token", ModelField.Integer("live_handler")
            .Nullable()
            .References("live_handler", "id"));
    }
}
