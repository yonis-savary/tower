using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_09_230001_AddSprintToTask : Migration
{
    public override string Name => "2026_11_09_23_00_01_AddSprintToTask.php";

    public override void Up(Plan plan, Database database)
    {
        plan.AddColumn("task", ModelField.Integer("sprint").References("sprint", "id"));
        plan.AddColumn("task", ModelField.String("description").NotNull());
        plan.AddColumn("task", ModelField.String("status", 20).NotNull());
        plan.AddColumn("task", ModelField.Integer("position").NotNull());
        plan.AddColumn("history", ModelField.Integer("task").References("task", "id"));
    }

    public override void Down(Plan plan, Database database)
    {
        plan.DropConstraint("history", "history_ibfk_3");
        plan.DropColumn("history", "task");
        plan.DropColumn("task", "position");
        plan.DropColumn("task", "status");
        plan.DropColumn("task", "description");
        plan.DropConstraint("task", "task_ibfk_2");
        plan.DropColumn("task", "sprint");
    }
}
