using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_09_150000_CreateUserTable : Migration
{
    public override string Name => "2026_11_09_15_00_00_CreateUserTable.php";

    public override void Up(Plan plan, Database database) =>
        plan.Create("user", [
            ModelField.Id(),
            ModelField.String("email", 255)
                .NotNull()
                .Unique(),
            ModelField.String("password_hash", 255).NotNull(),
            ModelField.Datetime("created_at").NotNull(),
            ModelField.Datetime("disabled_at"),
        ]);

    public override void Down(Plan plan, Database database) => plan.DropTable("user");
}
