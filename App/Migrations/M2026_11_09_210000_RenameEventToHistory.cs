using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_09_210000_RenameEventToHistory : Migration
{
    public override string Name => "2026_11_09_21_00_00_RenameEventToHistory.php";

    public override void Up(Plan plan, Database database)
    {
        plan.RenameField("event", "payload", "details");
        plan.AddColumn("event", ModelField.Integer("user").References("user", "id"));
        plan.RenameTable("event", "history");
    }

    public override void Down(Plan plan, Database database)
    {
        plan.DropConstraint("history", "history_ibfk_2");
        plan.DropColumn("history", "user");
        plan.RenameField("history", "details", "payload");
        plan.RenameTable("history", "event");
    }
}
