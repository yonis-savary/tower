using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_09_220000_CreateIntegrationTables : Migration
{
    public override string Name => "2026_11_09_22_00_00_CreateIntegrationTables.php";

    public override void Up(Plan plan, Database database)
    {
        plan.Create("integration", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.String("type", 30).NotNull(),
            ModelField.String("settings").NotNull(),
            ModelField.String("credentials").NotNull(),
            ModelField.Datetime("last_synced_at"),
            ModelField.String("last_error"),
            ModelField.Datetime("created_at").NotNull(),
        ]);
        plan.AddUniqueIndex("integration", "workspace", "type");

        plan.Create("pull_request", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.Integer("integration")
                .NotNull()
                .References("integration", "id"),
            ModelField.String("external_id", 64).NotNull(),
            ModelField.String("repository", 150).NotNull(),
            ModelField.String("source_branch", 255).NotNull(),
            ModelField.String("target_branch", 255).NotNull(),
            ModelField.String("source_commit", 64).NotNull(),
            ModelField.String("url", 500).NotNull(),
            ModelField.String("title", 500).NotNull(),
            ModelField.String("author", 255).NotNull(),
            ModelField.String("state", 20).NotNull(),
            ModelField.Boolean("draft").NotNull(),
            ModelField.Integer("comment_count").NotNull(),
            ModelField.String("pipeline_status", 20).NotNull(),
            ModelField.Datetime("synced_at").NotNull(),
        ]);
        plan.AddUniqueIndex("pull_request", "integration", "repository", "external_id");

        plan.Create("pull_request_approvals", [
            ModelField.Id(),
            ModelField.Integer("pull_request")
                .NotNull()
                .References("pull_request", "id"),
            ModelField.String("external_user_id", 64).NotNull(),
            ModelField.String("display_name", 255).NotNull(),
            ModelField.String("status", 20).NotNull(),
        ]);
        plan.AddUniqueIndex("pull_request_approvals", "pull_request", "external_user_id");
    }

    public override void Down(Plan plan, Database database)
    {
        plan.DropTable("pull_request_approvals");
        plan.DropTable("pull_request");
        plan.DropTable("integration");
    }
}
