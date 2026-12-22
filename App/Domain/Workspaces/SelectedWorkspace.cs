using Cube.Env.Sessions;

namespace App.Domain.Workspaces;

public static class SelectedWorkspace
{
    const string Key = "selected-workspace";


    public static long? Get(Session? session = null) =>
        (session ?? Session.Instance).Get(Key) is { } id ? Convert.ToInt64(id) : null;


    public static void Set(long workspace, Session? session = null) =>
        (session ?? Session.Instance).Set(Key, workspace);


    public static void Unset(Session? session = null) => (session ?? Session.Instance).Unset(Key);
}
