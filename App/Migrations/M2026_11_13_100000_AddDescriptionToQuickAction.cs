using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_13_100000_AddDescriptionToQuickAction : Migration
{
    public override string Name => "2026_11_13_10_00_00_AddDescriptionToQuickAction.php";

    public override void Up(Plan plan, Database database) => plan.AddColumn("quick_action", ModelField.String("description", 255));

    public override void Down(Plan plan, Database database) => plan.DropColumn("quick_action", "description");
}
