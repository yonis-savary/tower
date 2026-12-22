using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_12_22_100000_AddAgentStatusToTask : Migration
{
    public override void Up(Plan plan, Database database)
    {
        plan.AddColumn("task", ModelField.String("agent_status", 200).Nullable());
        plan.AddColumn("task", ModelField.String("agent_state", 20).Nullable());
        plan.AddColumn("task", ModelField.Datetime("agent_status_at").Nullable());
    }

    public override void Down(Plan plan, Database database)
    {
        plan.DropColumn("task", "agent_status_at");
        plan.DropColumn("task", "agent_state");
        plan.DropColumn("task", "agent_status");
    }
}
