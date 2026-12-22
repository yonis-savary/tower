using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_10_200000_CreateWebhookTables : Migration
{
    public override string Name => "2026_11_10_20_00_00_CreateWebhookTables.php";

    public override void Up(Plan plan, Database database)
    {
        plan.Create("webhook", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.String("name", 100).NotNull(),
            ModelField.String("uuid", 36)
                .NotNull()
                .Unique(),
            // Encrypted with APP_KEY, not hashed: an HMAC signature can only be checked with the secret itself
            ModelField.String("secret", 500),
            ModelField.String("events", 2500).NotNull(),
            ModelField.Boolean("enabled").NotNull(),
            ModelField.Datetime("created_at").NotNull(),
            ModelField.Datetime("last_called_at"),
        ]);

        plan.Create("webhook_call", [
            ModelField.Id(),
            ModelField.Integer("webhook")
                .NotNull()
                .References("webhook", "id"),
            ModelField.String("status", 20).NotNull(),
            ModelField.String("ip", 45),
            ModelField.String("user_agent", 255),
            // Only for an authenticated call: an unknown caller cannot fill the database
            ModelField.String("payload"),
            ModelField.Datetime("created_at").NotNull(),
        ]);
    }

    public override void Down(Plan plan, Database database)
    {
        plan.DropTable("webhook_call");
        plan.DropTable("webhook");
    }
}
