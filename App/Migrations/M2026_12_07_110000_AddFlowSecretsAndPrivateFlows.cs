using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_12_07_110000_AddFlowSecretsAndPrivateFlows : Migration
{
    public override string Name => "2026_12_07_11_00_00_AddFlowSecretsAndPrivateFlows.php";

    public override void Up(Plan plan, Database database)
    {
        plan.AddColumn("flow", ModelField.Boolean("private")
            .NotNull()
            .Default(false));

        // `flow` null: a secret of the workspace, that every flow may use; `value` is encrypted
        plan.Create("flow_secret", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.Integer("flow").References("flow", "id"),
            ModelField.Integer("user")
                .NotNull()
                .References("user", "id"),
            ModelField.String("name", 100).NotNull(),
            ModelField.String("value").NotNull(),
            ModelField.Datetime("created_at").NotNull(),
            ModelField.Datetime("updated_at").NotNull(),
        ]);
    }

    public override void Down(Plan plan, Database database)
    {
        plan.DropTable("flow_secret");
        plan.DropColumn("flow", "private");
    }
}
