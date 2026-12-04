using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_10_140000_AddSectionsToWorkspace : Migration
{
    public override string Name => "2026_11_10_14_00_00_AddSectionsToWorkspace.php";

    public override void Up(Plan plan, Database database) => plan.AddColumn("workspace", ModelField.String("sections", 255));

    public override void Down(Plan plan, Database database) => plan.DropColumn("workspace", "sections");
}
