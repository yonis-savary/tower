using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_24_100000_CreateAgendaTables : Migration
{
    public override string Name => "2026_11_24_10_00_00_CreateAgendaTables.php";

    public override void Up(Plan plan, Database database)
    {
        plan.Create("agenda_item", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.String("title", 255).NotNull(),
            ModelField.String("description").NotNull(),
            ModelField.Datetime("starts_at").NotNull(),
            // Exclusive, as FullCalendar reads it: an all-day item of one day ends at midnight the next day
            ModelField.Datetime("ends_at").NotNull(),
            ModelField.Boolean("all_day").NotNull(),
            ModelField.String("link", 2000),
            ModelField.Integer("created_by")
                .NotNull()
                .References("user", "id"),
            ModelField.Datetime("created_at").NotNull(),
            ModelField.Datetime("updated_at").NotNull(),
        ]);

        plan.Create("agenda_item_participant", [
            ModelField.Id(),
            ModelField.Integer("item")
                .NotNull()
                .References("agenda_item", "id"),
            ModelField.Integer("user")
                .NotNull()
                .References("user", "id"),
        ]);
        plan.AddUniqueIndex("agenda_item_participant", "item", "user");

        plan.AddColumn("workspace", ModelField.Integer("agenda_reminder_minutes").Nullable());
    }

    public override void Down(Plan plan, Database database)
    {
        plan.DropColumn("workspace", "agenda_reminder_minutes");
        plan.DropTable("agenda_item_participant");
        plan.DropTable("agenda_item");
    }
}
