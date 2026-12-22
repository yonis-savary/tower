using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_10_210000_AddSecuredToWebhook : Migration
{
    public override string Name => "2026_11_10_21_00_00_AddSecuredToWebhook.php";

    public override void Up(Plan plan, Database database)
    {
        // Chosen at creation, never changed: an unsecured webhook has no secret, its address is enough
        plan.AddColumn("webhook", ModelField.Boolean("secured")
            .NotNull()
            .Default(true));
        // For a database created before the secret became nullable in CreateWebhookTables
        plan.AlterColumn("webhook", "secret", ModelField.String("secret", 500));
    }

    public override void Down(Plan plan, Database database)
    {
        database.Exec("DELETE FROM webhook_call WHERE webhook IN (SELECT id FROM webhook WHERE secured = FALSE)");
        database.Exec("DELETE FROM webhook WHERE secured = FALSE");
        plan.AlterColumn("webhook", "secret", ModelField.String("secret", 500).NotNull());
        plan.DropColumn("webhook", "secured");
    }
}
