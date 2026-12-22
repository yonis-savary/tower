using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_25_100000_AddRecurrenceToAgendaItem : Migration
{
    public override string Name => "2026_11_25_10_00_00_AddRecurrenceToAgendaItem.php";

    public override void Up(Plan plan, Database database)
    {
        // daily, weekly, monthly, yearly; null for a single item
        plan.AddColumn("agenda_item", ModelField.String("recurrence", 10).Nullable());
        plan.AddColumn("agenda_item", ModelField.Integer("recurrence_interval")
            .NotNull()
            .Default(1));
        // ISO-8601 days of the week of a weekly item, separated by commas (1 = Monday)
        plan.AddColumn("agenda_item", ModelField.String("recurrence_weekdays", 20).Nullable());
        // Last day an occurrence may start on, included
        plan.AddColumn("agenda_item", ModelField.Date("recurrence_until").Nullable());

        // The days whose occurrence was removed from a recurring item, or detached into an item of its own
        plan.Create("agenda_item_exception", [
            ModelField.Id(),
            ModelField.Integer("item")
                .NotNull()
                .References("agenda_item", "id"),
            ModelField.Date("occurs_on").NotNull(),
        ]);
        plan.AddUniqueIndex("agenda_item_exception", "item", "occurs_on");
    }

    public override void Down(Plan plan, Database database)
    {
        plan.DropTable("agenda_item_exception");
        plan.DropColumn("agenda_item", "recurrence_until");
        plan.DropColumn("agenda_item", "recurrence_weekdays");
        plan.DropColumn("agenda_item", "recurrence_interval");
        plan.DropColumn("agenda_item", "recurrence");
    }
}
