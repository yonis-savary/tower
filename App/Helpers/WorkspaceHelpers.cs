using App.Domain.Workspaces;
using App.Models;
using Cube.Security;

namespace App.Helpers;

public static class WorkspaceHelpers
{
    public static long CurrentUserId(Authentication? authentication = null) =>
        Convert.ToInt64((authentication ?? Authentication.Instance).UserId());


    // The workspace the logged user, or the MCP token, acts on
    public static async Task<Workspace> CurrentWorkspace(Authentication? authentication = null)
    {
        var userId = CurrentUserId(authentication);
        return await Inject<WorkspaceService>().Current(userId)
               ?? throw new InvalidOperationException($"User {userId} is a member of no workspace");
    }


    public static async Task<long> CurrentWorkspaceId(Authentication? authentication = null) =>
        (await CurrentWorkspace(authentication)).Id;
}
