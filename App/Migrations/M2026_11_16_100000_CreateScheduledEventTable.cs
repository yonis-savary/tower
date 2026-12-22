using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_16_100000_CreateScheduledEventTable : Migration
{
    public override string Name => "2026_11_16_10_00_00_CreateScheduledEventTable.php";

    public override void Up(Plan plan, Database database) =>
        plan.Create("scheduled_event", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.String("name", 100).NotNull(),
            ModelField.String("type", 100).NotNull(),
            ModelField.String("payload").NotNull(),
            ModelField.String("cron", 100).NotNull(),
            // A cron has no year: a one-time schedule keeps its full date, and is disabled once it is reached
            ModelField.Datetime("run_at"),
            ModelField.Boolean("enabled").NotNull(),
            ModelField.Datetime("last_run_at"),
            ModelField.Datetime("created_at").NotNull(),
        ]);

    public override void Down(Plan plan, Database database) => plan.DropTable("scheduled_event");
}
