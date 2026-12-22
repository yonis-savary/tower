using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_30_100000_CreateSprintDocPageTable : Migration
{
    public override string Name => "2026_11_30_10_00_00_CreateSprintDocPageTable.php";

    public override void Up(Plan plan, Database database)
    {
        plan.Create("sprint_doc_page", [
            ModelField.Id(),
            ModelField.Integer("sprint")
                .NotNull()
                .References("sprint", "id"),
            ModelField.Integer("page")
                .NotNull()
                .References("doc_page", "id"),
            ModelField.Datetime("created_at").NotNull(),
        ]);
        plan.AddUniqueIndex("sprint_doc_page", "sprint", "page");
    }

    public override void Down(Plan plan, Database database) => plan.DropTable("sprint_doc_page");
}
