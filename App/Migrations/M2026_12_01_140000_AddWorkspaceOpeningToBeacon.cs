using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_12_01_140000_AddWorkspaceOpeningToBeacon : Migration
{
    public override string Name => "2026_12_01_14_00_00_AddWorkspaceOpeningToBeacon.php";

    public override void Up(Plan plan, Database database)
    {
        // Patterns of the workspace events the beacon configuration also receives; null keeps it closed
        plan.AddColumn("beacon", ModelField.String("receive_workspace", 2500));
        plan.AddColumn("beacon", ModelField.Boolean("emit_to_workspace")
            .NotNull()
            .Default(false));
    }

    public override void Down(Plan plan, Database database)
    {
        plan.DropColumn("beacon", "emit_to_workspace");
        plan.DropColumn("beacon", "receive_workspace");
    }
}
