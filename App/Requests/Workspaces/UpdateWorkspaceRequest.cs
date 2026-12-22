using App.Domain.Workspaces;
using App.Requests.Rules;
using Cube.Web.Http.Rules;

namespace App.Requests.Workspaces;

public sealed class UpdateWorkspaceRequest : WorkspaceNameRequest
{
    public override Rule GetRules() =>
        Rules()
            .With(
                new()
                {
                    ["accent_color"] = HexColor.Param(),
                    ["sections"] = Param.Array(Param.String().InArray(WorkspaceService.Sections)).Optional(),
                    ["mcp_access"] = Param.String()
                        .InArray(WorkspaceService.McpAccesses)
                        .Optional(),
                    ["agenda_reminder_minutes"] = Param.Integer(nullable: true)
                        .WithValueCondition(
                            minutes => (long)minutes! is >= 1 and <= WorkspaceService.MaxAgendaReminderMinutes,
                            $"{{key}} must be a number of minutes between 1 and {WorkspaceService.MaxAgendaReminderMinutes}, or null")
                        .Optional(),
                });
}
