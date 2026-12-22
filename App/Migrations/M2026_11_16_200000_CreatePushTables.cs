using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_16_200000_CreatePushTables : Migration
{
    public override string Name => "2026_11_16_20_00_00_CreatePushTables.php";

    public override void Up(Plan plan, Database database)
    {
        plan.Create("push_subscription", [
            ModelField.Id(),
            ModelField.Integer("user")
                .NotNull()
                .References("user", "id"),
            // Given by the push service of the browser, unique to this browser
            ModelField.String("endpoint", 500)
                .NotNull()
                .Unique(),
            ModelField.String("p256dh", 200).NotNull(),
            ModelField.String("auth", 100).NotNull(),
            ModelField.String("content_encoding", 20).NotNull(),
            ModelField.String("user_agent", 255),
            ModelField.Datetime("created_at").NotNull(),
            ModelField.Datetime("last_success_at"),
        ]);

        plan.Create("notification_rule", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.Integer("user")
                .NotNull()
                .References("user", "id"),
            ModelField.String("name", 100).NotNull(),
            ModelField.String("listen", 2500).NotNull(),
            // Null for the default text
            ModelField.String("title", 500),
            ModelField.String("body", 500),
            ModelField.Boolean("enabled").NotNull(),
            ModelField.Datetime("created_at").NotNull(),
        ]);
    }

    public override void Down(Plan plan, Database database)
    {
        plan.DropTable("notification_rule");
        plan.DropTable("push_subscription");
    }
}
