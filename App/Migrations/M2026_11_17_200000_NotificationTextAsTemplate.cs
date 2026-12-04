using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cube.Data.Sql;
using Cube.Data.Sql.Migrations;

namespace App.Migrations;

// The title and the body of a rule were {"mode": "raw"|"key", "value": ...} as JSON: they become templates
public sealed class M2026_11_17_200000_NotificationTextAsTemplate : Migration
{
    static readonly JsonSerializerOptions UnescapedJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public override string Name => "2026_11_17_20_00_00_NotificationTextAsTemplate.php";

    public override void Up(Plan plan, Database database)
    {
        foreach (var rule in database.Query("SELECT id, title, body FROM notification_rule"))
            database.Exec("UPDATE notification_rule SET title = {}, body = {} WHERE id = {}", ToTemplate(rule["title"] as string), ToTemplate(rule["body"] as string), rule["id"]);
    }

    // A key of the payload cannot be told from a raw text once written: both go back as raw text
    public override void Down(Plan plan, Database database)
    {
        foreach (var rule in database.Query("SELECT id, title, body FROM notification_rule"))
            database.Exec("UPDATE notification_rule SET title = {}, body = {} WHERE id = {}", ToRawText(rule["title"] as string), ToRawText(rule["body"] as string), rule["id"]);
    }

    static string? ToTemplate(string? stored)
    {
        if (stored is null || JsonNode.Parse(stored) is not JsonObject text || StringOf(text["value"]) is not { } value)
            return null;

        return StringOf(text["mode"]) == "key" ? $"{{payload.{value}}}" : value;
    }

    static string? ToRawText(string? template) =>
        template is null ? null : new JsonObject { ["mode"] = "raw", ["value"] = template }.ToJsonString(UnescapedJson);

    static string? StringOf(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
