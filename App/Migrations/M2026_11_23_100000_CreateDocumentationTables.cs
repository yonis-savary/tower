using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_23_100000_CreateDocumentationTables : Migration
{
    public override string Name => "2026_11_23_10_00_00_CreateDocumentationTables.php";

    public override void Up(Plan plan, Database database)
    {
        plan.Create("doc_page", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.Integer("parent").References("doc_page", "id"),
            ModelField.String("title", 255).NotNull(),
            ModelField.String("content").NotNull(),
            ModelField.String("tags", 1000).NotNull(),
            ModelField.Integer("version").NotNull(),
            ModelField.Datetime("archived_at"),
            ModelField.Integer("created_by")
                .NotNull()
                .References("user", "id"),
            ModelField.Integer("updated_by")
                .NotNull()
                .References("user", "id"),
            ModelField.Datetime("created_at").NotNull(),
            ModelField.Datetime("updated_at").NotNull(),
        ]);

        plan.Create("doc_page_version", [
            ModelField.Id(),
            ModelField.Integer("page")
                .NotNull()
                .References("doc_page", "id"),
            ModelField.Integer("version").NotNull(),
            ModelField.String("title", 255).NotNull(),
            ModelField.String("content").NotNull(),
            ModelField.String("tags", 1000).NotNull(),
            ModelField.Integer("user")
                .NotNull()
                .References("user", "id"),
            ModelField.String("token", 100),
            ModelField.Datetime("created_at").NotNull(),
        ]);
        plan.AddUniqueIndex("doc_page_version", "page", "version");

        plan.Create("doc_image", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.String("name", 255).NotNull(),
            ModelField.String("type", 50).NotNull(),
            ModelField.Integer("size").NotNull(),
            ModelField.String("file", 100).NotNull(),
            ModelField.Integer("user")
                .NotNull()
                .References("user", "id"),
            ModelField.Datetime("created_at").NotNull(),
        ]);
    }

    public override void Down(Plan plan, Database database)
    {
        plan.DropTable("doc_image");
        plan.DropTable("doc_page_version");
        plan.DropTable("doc_page");
    }
}
