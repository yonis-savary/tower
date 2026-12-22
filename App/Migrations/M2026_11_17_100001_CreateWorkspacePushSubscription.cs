using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_17_100001_CreateWorkspacePushSubscription : Migration
{
    public override string Name => "2026_11_17_10_00_01_CreateWorkspacePushSubscription.php";

    public override void Up(Plan plan, Database database)
    {
        plan.Create("push_subscription", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.Integer("user")
                .NotNull()
                .References("user", "id"),
            // Given by the push service of the browser: the same in every workspace it is enabled in
            ModelField.String("endpoint", 500).NotNull(),
            ModelField.String("p256dh", 200).NotNull(),
            ModelField.String("auth", 100).NotNull(),
            ModelField.String("content_encoding", 20).NotNull(),
            ModelField.String("user_agent", 255),
            ModelField.Datetime("created_at").NotNull(),
            ModelField.Datetime("last_success_at"),
        ]);
        plan.AddUniqueIndex("push_subscription", "endpoint", "workspace");
    }

    public override void Down(Plan plan, Database database) => plan.DropTable("push_subscription");
}
