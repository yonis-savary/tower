using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_09_190000_CreateAccessKeyTable : Migration
{
    public override string Name => "2026_11_09_19_00_00_CreateAccessKeyTable.php";

    public override void Up(Plan plan, Database database) =>
        plan.Create("access_key", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.String("name", 100).NotNull(),
            ModelField.String("client_id", 64)
                .NotNull()
                .Unique(),
            ModelField.String("secret_hash", 64).NotNull(),
            ModelField.Datetime("created_at").NotNull(),
            ModelField.Datetime("last_used_at"),
            ModelField.Datetime("revoked_at"),
        ]);

    public override void Down(Plan plan, Database database) => plan.DropTable("access_key");
}
