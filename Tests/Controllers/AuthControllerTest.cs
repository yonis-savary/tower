using App.Models;
using Tests.Support;

namespace Tests.Controllers;

public sealed class AuthControllerTest : TowerTestCase
{
    const string SessionCookie = "cube_session";
    const string RememberMeCookie = "remember-me-token";


    [Fact]
    public async Task ALoggedUserReadsThemselvesAndTheirDefaultWorkspace()
    {
        var user = await LoginAs();

        (await Get("/api/auth/me")).AssertOk()
            .AssertJson(
                new
                {
                    id = user.Id,
                    email = "ada@tower.test",
                });
        Assert.Equal(
            "Mon workspace",
            (await Get("/api/workspaces/current")).AssertOk()
            .Json()
            .GetProperty("name")
            .GetString());
        AssertModelExists<History>(
            new Dictionary<string, object?>
            {
                ["type"] = "user.logged_in",
                ["user"] = user.Id,
            });
    }


    [Fact]
    public async Task TheEmailIsReadWhateverItsCase()
    {
        await CreateUser();

        (await PostJson(
            "/api/auth/login",
            new
            {
                email = "Ada@Tower.TEST",
                password = Password,
            })).AssertOk();
    }


    [Fact]
    public async Task AWrongPasswordIsRefusedAndLoggedInTheWorkspacesOfTheAccount()
    {
        var user = await CreateUser();

        (await PostJson(
                "/api/auth/login",
                new
                {
                    email = user.Email,
                    password = "wrong",
                })).AssertUnauthorized()
            .AssertJson(new { error = "Invalid credentials" });
        (await Get("/api/auth/me")).AssertUnauthorized();
        AssertModelExists<History>(
            new Dictionary<string, object?>
            {
                ["type"] = "user.login_failed",
                ["user"] = null,
            });
    }


    [Fact]
    public async Task TooManyFailuresBlockTheAccountFromThisAddress()
    {
        var user = await CreateUser();
        for (var attempt = 0; attempt < 5; attempt++)
            (await PostJson(
                "/api/auth/login",
                new
                {
                    email = user.Email,
                    password = "wrong",
                })).AssertUnauthorized();

        var blocked = (await PostJson(
            "/api/auth/login",
            new
            {
                email = user.Email,
                password = Password,
            })).AssertTooManyRequests();

        Assert.True(int.Parse(blocked.Response.Headers["Retry-After"]) > 0);
    }


    [Fact]
    public async Task ADisabledAccountNoLongerLogsInNorKeepsItsSession()
    {
        var user = await LoginAs();
        user.DisabledAt = DateTime.UtcNow;
        user.Save();

        (await Get("/api/auth/me")).AssertUnauthorized();
        (await PostJson(
            "/api/auth/login",
            new
            {
                email = user.Email,
                password = Password,
            })).AssertUnauthorized();
    }


    [Fact]
    public async Task LoggingOutClosesTheSession()
    {
        await LoginAs();

        (await Post("/api/auth/logout")).AssertNoContent();
        (await Get("/api/auth/me")).AssertUnauthorized();
    }


    [Fact]
    public async Task TheBrowserIsLoggedBackInOnceItsSessionExpired()
    {
        var user = await LoginAs();
        Cookies.Remove(SessionCookie);

        (await Get("/api/auth/me")).AssertOk()
            .AssertJson(
                new
                {
                    id = user.Id,
                    email = user.Email,
                });
        Assert.Equal(
            "Mon workspace",
            (await Get("/api/workspaces/current")).AssertOk()
            .Json()
            .GetProperty("name")
            .GetString());
    }


    [Fact]
    public async Task LoggingOutForgetsTheBrowser()
    {
        await LoginAs();
        var remembered = Cookies[RememberMeCookie];

        (await Post("/api/auth/logout")).AssertNoContent();
        Cookies.Remove(SessionCookie);
        Cookies[RememberMeCookie] = remembered;

        (await Get("/api/auth/me")).AssertUnauthorized();
    }


    [Fact]
    public async Task ADisabledAccountIsNotLoggedBackIn()
    {
        var user = await LoginAs();
        user.DisabledAt = DateTime.UtcNow;
        user.Save();
        Cookies.Remove(SessionCookie);

        (await Get("/api/auth/me")).AssertUnauthorized();
    }


    [Fact]
    public async Task RegistrationIsClosedByDefault()
    {
        (await Get("/api/auth/registration")).AssertOk().AssertJson(new { open = false });
        (await PostJson(
            "/api/auth/register",
            new
            {
                email = "new@tower.test",
                password = Password,
            })).AssertForbidden();
    }


    [Fact]
    public async Task AShortPasswordIsRefused()
    {
        (await PostJson(
            "/api/auth/register",
            new
            {
                email = "new@tower.test",
                password = "short",
            })).AssertUnprocessableContent();
    }


    [Fact]
    public async Task AnAccountKeptFromThePhpApplicationLogsInAndLosesItsBcryptHash()
    {
        var user = await CreateUser();
        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(Password).Replace("$2a$", "$2y$");
        await user.SaveAsync();

        (await PostJson(
            "/api/auth/login",
            new
            {
                email = user.Email,
                password = "wrong",
            })).AssertUnauthorized();
        (await PostJson(
            "/api/auth/login",
            new
            {
                email = user.Email,
                password = Password,
            })).AssertOk();

        Assert.DoesNotContain("$2y$", (await User.FindAsync(user.Id))!.PasswordHash);
        (await Post("/api/auth/logout")).AssertNoContent();
        (await PostJson(
            "/api/auth/login",
            new
            {
                email = user.Email,
                password = Password,
            })).AssertOk();
    }


    [Fact]
    public async Task ThePasswordChangesOnlyWithTheCurrentOne()
    {
        var user = await LoginAs();

        (await PutJson(
            "/api/auth/password",
            new
            {
                current_password = "wrong",
                new_password = "another long one",
            })).AssertUnprocessableContent();
        (await PutJson(
            "/api/auth/password",
            new
            {
                current_password = Password,
                new_password = "another long one",
            })).AssertNoContent();

        (await Post("/api/auth/logout")).AssertNoContent();
        (await PostJson(
            "/api/auth/login",
            new
            {
                email = user.Email,
                password = "another long one",
            })).AssertOk();
    }
}
