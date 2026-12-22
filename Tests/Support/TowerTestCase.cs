using App.Domain.Accounts;
using App.Models;
using Cube.Core;
using Cube.Env;
using Cube.Env.Caches;
using Cube.Env.Caches.Drivers;
using Cube.Testing;
using Cube.Web.Websockets;
using Cube.Web.Websockets.Relays;

namespace Tests.Support;

public abstract class TowerTestCase : CubeTestCase
{
    public const string Password = "correct horse battery";


    // The default relay lives as long as the process: a test must not receive the signals of another
    protected TowerTestCase()
    {
        Scope.Current.Provide(new WebsocketRouter(new WebsocketConfiguration(relay: new LocalWebsocketRelay())));
        // CubeTestCase builds its cache on the configured disk driver, whose folder is the storage of the first test
        Scope.Current.Provide(new Cache(new MemoryCacheDriver()));
        AppEnvironment.Instance.Set("APP_KEY", "tests-only-key-of-at-least-32-bytes");
    }


    protected async Task<User> CreateUser(string email = "ada@tower.test", string password = Password) =>
        (await Inject<UserRegistration>().Register(email, password))!;


    protected async Task<User> LoginAs(string email = "ada@tower.test")
    {
        var user = await User.FindWhereAsync(new Dictionary<string, object?> { ["email"] = email })
                   ?? await CreateUser(email);
        (await PostJson(
            "/api/auth/login",
            new
            {
                email,
                password = Password,
            })).AssertOk();
        return user;
    }


    protected static Workspace WorkspaceOf(User user) =>
        Workspace.Select()
            .Where("author", user.Id)
            .First()!;
}
