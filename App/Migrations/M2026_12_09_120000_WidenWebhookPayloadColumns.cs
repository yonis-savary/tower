using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;
using Cube.Queues.Drivers;

namespace App.Migrations;

// A flow webhook carries up to 1 MiB through the queue into the steps of its run: TEXT stops at 64 KiB on MySQL
public sealed class M2026_12_09_120000_WidenWebhookPayloadColumns : Migration
{
    public override string Name => "2026_12_09_12_00_00_WidenWebhookPayloadColumns.php";

    public override void Up(Plan plan, Database database)
    {
        plan.AlterColumn("flow_run", "steps", ModelField.String("steps").NotNull());

        // The queue driver creates its table on first use
        var queue = new DatabaseQueueDriver().Table;
        if (database.HasTable(queue))
            plan.AlterColumn(queue, "payload", ModelField.String("payload").NotNull());
    }

    public override void Down(Plan plan, Database database)
    {
    }
}
