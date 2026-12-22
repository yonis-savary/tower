using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;
using Cube.Data.Sql.Migrations.Plans;

namespace App.Migrations;

// The flows replace the webhooks, the scheduled events, the notification rules and the beacons. Down gives the tables
// back empty
public sealed class M2026_12_07_120000_DropReplacedAutomations : Migration
{
    public override string Name => "2026_12_07_12_00_00_DropReplacedAutomations.php";

    public override void Up(Plan plan, Database database)
    {
        // Without its beacon, a beacon key would receive every event of the workspace
        database.Exec("UPDATE access_key SET revoked_at = CURRENT_TIMESTAMP WHERE beacon IS NOT NULL AND revoked_at IS NULL");
        // MySQL refuses to drop a column a foreign key still uses; SQLite drops the key with the column
        if (plan is MySqlPlan)
            plan.DropConstraint("access_key", "access_key_ibfk_3");
        plan.DropColumn("access_key", "beacon");

        plan.DropTable("webhook_call");
        plan.DropTable("webhook");
        plan.DropTable("beacon");
        plan.DropTable("scheduled_event");
        plan.DropTable("notification_rule");
    }

    public override void Down(Plan plan, Database database)
    {
        plan.Create("notification_rule", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.Integer("user")
                .NotNull()
                .References("user", "id"),
            ModelField.String("name", 100).NotNull(),
            ModelField.Json("listen").NotNull(),
            ModelField.String("title", 500),
            ModelField.String("body", 500),
            ModelField.Boolean("enabled").NotNull(),
            ModelField.Datetime("created_at").NotNull(),
        ]);

        plan.Create("scheduled_event", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.String("name", 100).NotNull(),
            ModelField.String("type", 100).NotNull(),
            ModelField.String("payload").NotNull(),
            ModelField.String("cron", 100).NotNull(),
            ModelField.Datetime("run_at"),
            ModelField.Boolean("enabled").NotNull(),
            ModelField.Datetime("last_run_at"),
            ModelField.Datetime("created_at").NotNull(),
        ]);

        plan.Create("beacon", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.String("name", 100).NotNull(),
            ModelField.Integer("history").NotNull(),
            ModelField.Integer("created_by")
                .NotNull()
                .References("user", "id"),
            ModelField.Datetime("expires_at").NotNull(),
            ModelField.Datetime("expired_at"),
            ModelField.Datetime("created_at").NotNull(),
            ModelField.Json("receive_workspace"),
            ModelField.Boolean("emit_to_workspace")
                .NotNull()
                .Default(false),
        ]);

        plan.Create("webhook", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.String("name", 100).NotNull(),
            ModelField.String("uuid", 36)
                .NotNull()
                .Unique(),
            ModelField.String("secret", 500),
            ModelField.Json("events").NotNull(),
            ModelField.Boolean("enabled").NotNull(),
            ModelField.Datetime("created_at").NotNull(),
            ModelField.Datetime("last_called_at"),
            ModelField.Boolean("secured")
                .NotNull()
                .Default(true),
            ModelField.Integer("beacon").References("beacon", "id"),
        ]);

        plan.Create("webhook_call", [
            ModelField.Id(),
            ModelField.Integer("webhook")
                .NotNull()
                .References("webhook", "id"),
            ModelField.String("status", 20).NotNull(),
            ModelField.String("ip", 45),
            ModelField.String("user_agent", 255),
            ModelField.String("payload"),
            ModelField.Datetime("created_at").NotNull(),
        ]);

        plan.AddColumn("access_key", ModelField.Integer("beacon")
            .Nullable()
            .References("beacon", "id"));
    }
}
