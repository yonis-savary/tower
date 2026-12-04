using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_21_100000_AddLinkToTask : Migration
{
    public override string Name => "2026_11_21_10_00_00_AddLinkToTask.php";

    public override void Up(Plan plan, Database database) => plan.AddColumn("task", ModelField.String("link", 2000).Nullable());

    public override void Down(Plan plan, Database database) => plan.DropColumn("task", "link");
}
