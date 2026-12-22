using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_30_140000_CreateBeaconTable : Migration
{
    public override string Name => "2026_11_30_14_00_00_CreateBeaconTable.php";

    public override void Up(Plan plan, Database database)
    {
        plan.AddColumn("history", ModelField.Integer("parent")
            .Nullable()
            .References("history", "id"));

        plan.Create("beacon", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.String("name", 100).NotNull(),
            // No foreign key: the history purge and the beacon purge run in no given order
            ModelField.Integer("history").NotNull(),
            ModelField.Integer("created_by")
                .NotNull()
                .References("user", "id"),
            ModelField.Datetime("expires_at").NotNull(),
            ModelField.Datetime("expired_at"),
            ModelField.Datetime("created_at").NotNull(),
        ]);

        plan.AddColumn("webhook", ModelField.Integer("beacon")
            .Nullable()
            .References("beacon", "id"));
        plan.AddColumn("access_key", ModelField.Integer("beacon")
            .Nullable()
            .References("beacon", "id"));
    }

    public override void Down(Plan plan, Database database)
    {
        // MySQL refuses to drop a column a foreign key still uses
        plan.DropConstraint("access_key", "access_key_ibfk_3");
        plan.DropColumn("access_key", "beacon");
        plan.DropConstraint("webhook", "webhook_ibfk_2");
        plan.DropColumn("webhook", "beacon");
        plan.DropTable("beacon");
        plan.DropConstraint("history", "history_ibfk_4");
        plan.DropColumn("history", "parent");
    }
}
