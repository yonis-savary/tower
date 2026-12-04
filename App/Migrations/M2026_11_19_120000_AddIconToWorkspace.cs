using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_19_120000_AddIconToWorkspace : Migration
{
    public override string Name => "2026_11_19_12_00_00_AddIconToWorkspace.php";

    // The file in Storage/WorkspaceIcons, named anew on each upload so that the name also versions the icon
    public override void Up(Plan plan, Database database) => plan.AddColumn("workspace", ModelField.String("icon", 100).Nullable());

    public override void Down(Plan plan, Database database) => plan.DropColumn("workspace", "icon");
}
