using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_17_220000_AddHandlersToAccessKey : Migration
{
    public override string Name => "2026_11_17_22_00_00_AddHandlersToAccessKey.php";

    // Written into the downloaded configuration, never sent to a device
    public override void Up(Plan plan, Database database) => plan.AddColumn("access_key", ModelField.String("handlers"));

    public override void Down(Plan plan, Database database) => plan.DropColumn("access_key", "handlers");
}
