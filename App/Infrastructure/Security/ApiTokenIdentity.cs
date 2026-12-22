using App.Domain.Histories;
using App.Domain.Workspaces;
using App.Models;
using Cube.Core;
using Cube.Env.Sessions;
using Cube.Env.Sessions.Stores;
using Cube.Security;

namespace App.Infrastructure.Security;

// Runs a callback as the user of a token, on the workspace of the token, logged in the history under its name. The
// session is a fresh one, in memory, that nothing saves: a token never opens a session, nor touches that of the
// request
public static class ApiTokenIdentity
{
    public static Task<T> ActAs<T>(ApiToken token, Func<Task<T>> callback) =>
        Scope.RunAsync(async () =>
        {
            var session = Scope.Current.Provide(new Session(new SessionConfiguration(store: new MemorySessionStore())));
            var authentication =
                Scope.Current.Provide(new Authentication(AuthenticationConfiguration.Resolve(), session));
            authentication.Login((await User.FindAsync(token.User))!);
            SelectedWorkspace.Set(token.Workspace, session);
            Scope.Current.Provide(new HistoryActor(HistoryService.OriginMcp, token.Name));

            return await callback();
        });
}
