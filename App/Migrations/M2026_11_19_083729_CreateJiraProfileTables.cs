using System.Text.Json.Nodes;
using Cube.Data.Models;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

public sealed class M2026_11_19_083729_CreateJiraProfileTables : Migration
{
    static readonly string[] MovedSettings = ["board", "columns", "done_statuses"];

    public override string Name => "2026_11_19_08_37_29_CreateJiraProfileTables.php";

    public override void Up(Plan plan, Database database)
    {
        plan.Create("jira_profile", [
            ModelField.Id(),
            ModelField.Integer("workspace")
                .NotNull()
                .References("workspace", "id"),
            ModelField.Integer("integration")
                .NotNull()
                .References("integration", "id"),
            ModelField.String("name", 100),
            ModelField.Integer("board").NotNull(),
            ModelField.String("board_name", 255),
            ModelField.String("jql", 1000),
            ModelField.String("columns").NotNull(),
            ModelField.String("done_statuses").NotNull(),
            ModelField.Datetime("synced_at"),
            ModelField.Datetime("created_at").NotNull(),
        ]);

        plan.Create("jira_issue_profile", [
            ModelField.Id(),
            ModelField.Integer("jira_issue")
                .NotNull()
                .References("jira_issue", "id"),
            ModelField.Integer("jira_profile")
                .NotNull()
                .References("jira_profile", "id"),
        ]);
        plan.AddUniqueIndex("jira_issue_profile", "jira_issue", "jira_profile");

        foreach (var integration in database.Query("SELECT * FROM integration WHERE type = 'jira'"))
            MoveBoardToProfile(database, integration);
    }

    public override void Down(Plan plan, Database database)
    {
        foreach (var integration in database.Query("SELECT * FROM integration WHERE type = 'jira'"))
        {
            var profile = database.Query("SELECT * FROM jira_profile WHERE integration = {} ORDER BY id LIMIT 1", integration["id"]).FirstOrDefault();
            if (profile is null)
                continue;

            var settings = ReadSettings(integration);
            settings["board"] = Convert.ToInt64(profile["board"]);
            settings["columns"] = JsonNode.Parse((string)profile["columns"]!);
            settings["done_statuses"] = JsonNode.Parse((string)profile["done_statuses"]!);
            database.Exec("UPDATE integration SET settings = {} WHERE id = {}", settings.ToJsonString(), integration["id"]);
        }

        plan.DropTable("jira_issue_profile");
        plan.DropTable("jira_profile");
    }

    static void MoveBoardToProfile(Database database, IReadOnlyDictionary<string, object?> integration)
    {
        var settings = ReadSettings(integration);
        if (settings["board"] is { } board)
            CreateFirstProfile(database, integration, settings, board);

        foreach (var moved in MovedSettings)
            settings.Remove(moved);
        database.Exec("UPDATE integration SET settings = {} WHERE id = {}", settings.ToJsonString(), integration["id"]);
    }

    // The configured board becomes the first profile, already synchronized: its issues are not announced again
    static void CreateFirstProfile(Database database, IReadOnlyDictionary<string, object?> integration, JsonObject settings, JsonNode board)
    {
        var profile = database.Insert(
            database.Build(
                "INSERT INTO jira_profile (workspace, integration, board, columns, done_statuses, synced_at, created_at) VALUES ({}, {}, {}, {}, {}, {}, {})",
                integration["workspace"],
                integration["id"],
                board.ToString(),
                settings["columns"]?.ToJsonString() ?? "[]",
                settings["done_statuses"]?.ToJsonString() ?? "[]",
                integration["last_synced_at"],
                DateTime.UtcNow),
            "id");

        database.Exec(
            "INSERT INTO jira_issue_profile (jira_issue, jira_profile) SELECT id, {} FROM jira_issue WHERE integration = {} AND tracked = TRUE",
            profile,
            integration["id"]);
    }

    static JsonObject ReadSettings(IReadOnlyDictionary<string, object?> integration) =>
        JsonNode.Parse((string)integration["settings"]!) as JsonObject ?? [];
}
