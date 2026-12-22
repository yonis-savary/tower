using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_27_150000_AddCreatedByToAccessKey : Migration
{
    public override string Name => "2026_11_27_15_00_00_AddCreatedByToAccessKey.php";

    // Null for the keys created before: nobody can be told apart as their creator
    public override void Up(Plan plan, Database database) =>
        plan.AddColumn("access_key", ModelField.Integer("created_by")
            .Nullable()
            .References("user", "id"));

    public override void Down(Plan plan, Database database)
    {
        // MySQL refuses to drop a column a foreign key still uses
        plan.DropConstraint("access_key", "access_key_ibfk_2");
        plan.DropColumn("access_key", "created_by");
    }
}
