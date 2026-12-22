using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_10_000000_AddListenAndDeliveryStatus : Migration
{
    public override string Name => "2026_11_10_00_00_00_AddListenAndDeliveryStatus.php";

    public override void Up(Plan plan, Database database)
    {
        // A configuration receives every event by default
        plan.AddColumn("access_key", ModelField.String("listen", 1000)
            .NotNull()
            .Default("[\"*\"]"));

        // Deliveries written before the connector answered have no known status
        plan.AddColumn("event_delivery", ModelField.String("status", 20)
            .NotNull()
            .Default("unknown"));
        plan.AddColumn("event_delivery", ModelField.Integer("exit_code"));
        plan.AddColumn("event_delivery", ModelField.Integer("access_key").References("access_key", "id"));
    }

    public override void Down(Plan plan, Database database)
    {
        plan.DropConstraint("event_delivery", "event_delivery_ibfk_2");
        plan.DropColumn("event_delivery", "access_key");
        plan.DropColumn("event_delivery", "exit_code");
        plan.DropColumn("event_delivery", "status");
        plan.DropColumn("access_key", "listen");
    }
}
