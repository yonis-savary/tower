using App.Domain.Events;
using App.Domain.Histories;
using App.Domain.Workspaces;
using App.Models;

namespace App.Domain.Accounts;

public sealed class LoginHistory(HistoryService history, EventAnnouncer announcer, WorkspaceService workspaces)
{
    public const string LoggedInType = "user.logged_in";
    public const string LoginFailedType = "user.login_failed";


    public Task LoggedIn(User user) => Log(user, LoggedInType, user.Id);


    public async Task Failed(string email)
    {
        if (await User.FindWhereAsync(new Dictionary<string, object?> { ["email"] = email }) is not { } user)
            return;

        // Whoever tried is unknown: the line names the account, not an author
        await Log(user, LoginFailedType, null);
    }


    async Task Log(User user, string type, long? author)
    {
        var payload = new Dictionary<string, object?>
        {
            ["user"] = user.Id,
            ["email"] = user.Email,
        };

        foreach (var workspace in await workspaces.ListFor(user.Id))
        {
            var line = await history.Log(
                workspace.Id,
                type,
                new Dictionary<string, object?> { ["email"] = user.Email },
                HistoryService.OriginUser,
                author);
            await announcer.Announce(line, payload);
        }
    }
}
