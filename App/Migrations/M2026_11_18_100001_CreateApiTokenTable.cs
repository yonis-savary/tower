using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_18_100001_CreateApiTokenTable : Migration
{
    public override string Name => "2026_11_18_10_00_01_CreateApiTokenTable.php";

    public override void Up(Plan plan, Database database) =>
        plan.Create("api_token", [
            ModelField.Id(),
            ModelField.Integer("user")
                .NotNull()
                .References("user", "id"),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.String("name", 100).NotNull(),
            // Only the SHA-256 of the token is kept: it is shown once, at creation
            ModelField.String("token_hash", 64)
                .NotNull()
                .Unique(),
            ModelField.String("scope", 10).NotNull(),
            ModelField.Datetime("created_at").NotNull(),
            ModelField.Datetime("last_used_at"),
            ModelField.Datetime("expires_at"),
        ]);

    public override void Down(Plan plan, Database database) => plan.DropTable("api_token");
}
