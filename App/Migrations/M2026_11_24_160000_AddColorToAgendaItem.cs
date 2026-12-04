using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_24_160000_AddColorToAgendaItem : Migration
{
    public override string Name => "2026_11_24_16_00_00_AddColorToAgendaItem.php";

    public override void Up(Plan plan, Database database) => plan.AddColumn("agenda_item", ModelField.String("color", 7).Nullable());

    public override void Down(Plan plan, Database database) => plan.DropColumn("agenda_item", "color");
}
