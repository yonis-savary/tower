using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_09_210001_CreateEventDeliveryTable : Migration
{
    public override string Name => "2026_11_09_21_00_01_CreateEventDeliveryTable.php";

    public override void Up(Plan plan, Database database) =>
        plan.Create("event_delivery", [
            ModelField.Id(),
            ModelField.Integer("history")
                .NotNull()
                .References("history", "id"),
            ModelField.String("connection_uuid", 36).NotNull(),
            ModelField.String("hostname", 150),
            ModelField.String("payload").NotNull(),
            ModelField.String("response"),
            ModelField.Datetime("responded_at"),
        ]);

    public override void Down(Plan plan, Database database) => plan.DropTable("event_delivery");
}
