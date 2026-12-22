using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_17_220001_CreateConfigDownloadTable : Migration
{
    public override string Name => "2026_11_17_22_00_01_CreateConfigDownloadTable.php";

    public override void Up(Plan plan, Database database) =>
        plan.Create("config_download", [
            ModelField.Id(),
            ModelField.Integer("access_key")
                .NotNull()
                .References("access_key", "id"),
            ModelField.String("token_hash", 64)
                .NotNull()
                .Unique(),
            ModelField.String("format", 10).NotNull(),
            // The configuration with its secret, encrypted with APP_KEY
            ModelField.String("payload").NotNull(),
            ModelField.Datetime("expires_at").NotNull(),
            ModelField.Datetime("used_at"),
            ModelField.Datetime("created_at").NotNull(),
        ]);

    public override void Down(Plan plan, Database database) => plan.DropTable("config_download");
}
