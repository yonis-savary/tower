using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

// A browser now receives the notifications of the workspaces it was enabled in only: the subscriptions, which cannot be given a workspace, are dropped
public sealed class M2026_11_17_100000_DropUserPushSubscription : Migration
{
    public override string Name => "2026_11_17_10_00_00_DropUserPushSubscription.php";

    public override void Up(Plan plan, Database database) => plan.DropTable("push_subscription");

    public override void Down(Plan plan, Database database) =>
        plan.Create("push_subscription", [
            ModelField.Id(),
            ModelField.Integer("user")
                .NotNull()
                .References("user", "id"),
            ModelField.String("endpoint", 500)
                .NotNull()
                .Unique(),
            ModelField.String("p256dh", 200).NotNull(),
            ModelField.String("auth", 100).NotNull(),
            ModelField.String("content_encoding", 20).NotNull(),
            ModelField.String("user_agent", 255),
            ModelField.Datetime("created_at").NotNull(),
            ModelField.Datetime("last_success_at"),
        ]);
}
