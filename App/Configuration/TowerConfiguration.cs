using App.Domain.Documentation;
using App.Infrastructure.Push;
using App.Infrastructure.Sandbox;
using App.Infrastructure.Security;
using App.Infrastructure.Web;
using App.Queues;
using Cube.Data;
using Cube.Data.Sql;
using Cube.Env.Caches;
using Cube.Env.Caches.Drivers;
using Cube.Env.Configuration;
using Cube.Env.Sessions;
using Cube.Env.Sessions.Stores;
using Cube.Queues;
using Cube.Queues.Drivers;
using Cube.Security;
using Cube.Web.Http;
using Cube.Web.Routing;
using Cube.Web.Runners;
using Cube.Web.Websockets;

namespace App.Configuration;

public sealed class TowerConfiguration : ConfigurationSource
{
    const string FrontendBuild = "Frontend/dist";


    public override IEnumerable<ConfigurationElement> GetElements()
    {
        // The timezone crons, the agenda and the days of the history are read in; dates are stored in UTC
        yield return new DateTimeConfiguration(
            timezone: Env("APP_TIMEZONE") is { Length: > 0 } timezone ? timezone : "Europe/Paris");

        yield return new DatabaseConfiguration(
            driver: DatabaseDrivers.MySql,
            database: Env("DB_NAME"),
            host: Env("DB_HOST"),
            port: int.Parse(Env("DB_PORT") ?? "3306"),
            user: Env("DB_USER"),
            password: Env("DB_PASSWORD"));

        yield return new RouterConfiguration(
            // Without a build, Vite serves the frontend
            apis: Directory.Exists(FrontendBuild) ? [new FrontendServer(FrontendBuild)] : [],
            commonMiddlewares: [typeof(RememberMe)],
            securityHeaders: new Dictionary<string, string>
            {
                ["X-Frame-Options"] = "DENY",
                // The build loads no inline script: an injected one would not run
                ["Content-Security-Policy"] =
                    "script-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'",
                // Images of the documentation may come from other sites: they do not learn the page that shows them
                ["Referrer-Policy"] = "same-origin",
            },
            // Required behind a reverse proxy: only its X-Forwarded-Proto puts wss:// in a connector configuration, only its X-Forwarded-For names the client
            trustedProxies: Env("TRUSTED_PROXIES") is { Length: > 0 } proxies
                ? proxies.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : [],
            // A documentation image comes in base64, a third heavier, inside a JSON body
            maxBodySize: DocumentationImages.MaxSize * 4 / 3 + Upload.MB);

        var localOrigins =
            $"http://localhost:{Env("TOWER_VITE_DEV_PORT", "5173")},http://localhost:{Env("TOWER_HTTP_PORT", "8081")}";
        yield return new WebsocketConfiguration(
            allowedOrigins: Env("WEBSOCKET_ALLOWED_ORIGINS", localOrigins)!.Split(','));

        yield return new SessionConfiguration(
            store: new DatabaseSessionStore(
                lifetime: TimeSpan.FromMinutes(int.Parse(Env("SESSION_LIFETIME", "120")!))));

        yield return new AuthenticationConfiguration(new ActiveUserAuthentication());

        // Remember-me tokens live in the cache: in memory, a restart would log everyone out
        yield return new CacheConfiguration(new LocalDiskCacheDriver());

        // Printed by `app:push-keys`. Empty: push notifications are hidden
        yield return new PushConfiguration(Env("VAPID_PUBLIC_KEY"), Env("VAPID_PRIVATE_KEY"), Env("VAPID_SUBJECT"));

        // Shared by the sandbox service and Tower. Empty: live handlers can be written, never run
        yield return new SandboxConfiguration(
            Env("SANDBOX_TOKEN"),
            Env("SANDBOX_SOCKET", "/run/sandbox/sandbox.sock")!);

        // The live handlers and the flows are run from workers of the web process, which share the
        // items through the database with the other instances. The schedules run from it too: one container is Tower
        yield return new QueueConfiguration(new DatabaseQueueDriver());
        yield return new WebProcessRunnersConfiguration(
            queues: [typeof(FlowQueue), typeof(ScriptQueue)],
            scheduler: true);

        // Closed: accounts are created with `app:create-user <email>`
        yield return new RegistrationConfiguration(open: Env("REGISTRATION_OPEN") == "true");
    }
}
