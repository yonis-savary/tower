using App.Domain.Workspaces;
using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("accent_color", "icon", "agenda_reminder_minutes")]
public sealed class WorkspaceResource(WorkspaceIconService icons) : ModelResource<Workspace>
{
    public override object ToOutput(Workspace workspace) =>
        new
        {
            id = workspace.Id,
            name = workspace.Name,
            accent_color = workspace.AccentColor,
            sections = WorkspaceService.SectionsOf(workspace),
            mcp_access = workspace.McpAccess,
            agenda_reminder_minutes = workspace.AgendaReminderMinutes,
            author = workspace.Author,
            // The uploaded image, null when there is none
            icon = workspace.Icon is null ? null : IconUrl(workspace),
            // Always answers: the uploaded image, else the logo of Tower in the workspace color
            favicon_url = IconUrl(workspace),
        };


    string IconUrl(Workspace workspace) => $"/api/workspaces/{workspace.Id}/icon?v={icons.Version(workspace)}";
}
