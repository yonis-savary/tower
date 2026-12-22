using App.Domain.Accounts;
using App.Domain.Workspaces;
using App.Infrastructure.Security;
using App.Middlewares;
using App.Models;
using App.Requests.Accounts;
using App.Resources;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;
using Cube.Web.Routing;

namespace App.Controllers;

public sealed class AuthController(
    Authentication authentication,
    UserRegistration registration,
    WorkspaceService workspaces,
    AccountService accounts,
    RegistrationConfiguration registrationConfiguration,
    LoginHistory logins,
    LoginThrottle throttle,
    RememberMe rememberMe,
    UserResource users) : Controller
{
    public override void Routes(Router router)
    {
        router.Group(
            "/api/auth",
            routes:
            [
                Route.Get("/registration", Registration),
                Route.Post("/register", Register),
                Route.Post("/login", Login),
            ]);

        router.Group(
            "/api/auth",
            [typeof(IsAuthenticated)],
            routes:
            [
                Route.Post("/logout", Logout),
                Route.Get("/me", CurrentUser),
                Route.Put("/password", ChangePassword),
            ]);
    }


    [Endpoint(
        "Read registration",
        Description = "Whether anyone may create an account from the login page (REGISTRATION_OPEN)",
        OperationId = "readRegistration")]
    [RawResponse(
        Json = """{"open": false}""",
        Description = "Whether registration is open")]
    public object Registration(Request request) => new { open = registrationConfiguration.Open };


    [Endpoint(
        "Register",
        Description = "Creates an account with its first workspace, then opens a session",
        OperationId = "register")]
    [ResourceResponse(
        typeof(UserResource),
        Status = StatusCode.Created,
        Description = "The created user, now logged in")]
    [RawResponse(
        Status = StatusCode.Forbidden,
        Json = """{"error": "Registration is closed"}""",
        Description = "Registration is closed on this instance")]
    [RawResponse(
        Status = StatusCode.Conflict,
        Json = """{"error": "Email already used"}""",
        Description = "An account already uses this email")]
    public async Task<Response> Register(RegisterRequest request)
    {
        if (!registrationConfiguration.Open)
            return Response.Json(new { error = "Registration is closed" }, StatusCode.Forbidden);

        if (await registration.Register(
                request.Validated<string>("email")!,
                request.Validated<string>("password")!) is not { } user)
            return Response.Json(new { error = "Email already used" }, StatusCode.Conflict);

        authentication.Login(user);
        await workspaces.SelectFirst(user.Id);

        return await rememberMe.RegisterAsync(user, Response.Json(users.Of(user), StatusCode.Created));
    }


    [Endpoint(
        "Log in",
        Description = "Opens a session from an email and a password, and remembers the browser for 14 days",
        OperationId = "login")]
    [ResourceResponse(
        typeof(UserResource),
        Description = "The logged in user")]
    [RawResponse(
        Status = StatusCode.Unauthorized,
        Json = """{"error": "Invalid credentials"}""",
        Description = "Wrong email or password, or disabled account")]
    [RawResponse(
        Status = StatusCode.TooManyRequests,
        Json = """{"error": "Too many failed attempts, try again later"}""",
        Description = "Too many failures for this account from this address, or from this address")]
    public async Task<Response> Login(LoginRequest request)
    {
        var email = request.Validated<string>("email")!;
        var address = request.GetClientIp();
        var blockedFor = await throttle.BlockedFor(email, address);
        if (blockedFor > TimeSpan.Zero)
        {
            return Response.Json(
                    new { error = "Too many failed attempts, try again later" },
                    StatusCode.TooManyRequests)
                .WithHeaders(
                    new Dictionary<string, string>
                    {
                        ["Retry-After"] = ((int)Math.Ceiling(blockedFor.TotalSeconds)).ToString(),
                    });
        }

        if (!await authentication.AttemptAsync(email, request.Validated<string>("password")))
        {
            await throttle.Failed(email, address);
            await logins.Failed(email);
            return Response.Json(new { error = "Invalid credentials" }, StatusCode.Unauthorized);
        }

        await throttle.Succeeded(email, address);

        var user = authentication.User<User>();
        await workspaces.CreateDefault(user);
        await workspaces.SelectFirst(user.Id);
        await logins.LoggedIn(user);

        return await rememberMe.RegisterAsync(user, Response.Json(users.Of(user)));
    }


    [Endpoint(
        "Log out",
        Description = "Closes the current session and forgets the browser",
        OperationId = "logout")]
    [NoContentResponse("The session is closed")]
    public void Logout(Request request)
    {
        authentication.Logout();
        SelectedWorkspace.Unset();
    }


    [Endpoint(
        "Current user",
        Description = "The user of the current session",
        OperationId = "getCurrentUser")]
    [ResourceResponse(
        typeof(UserResource),
        Description = "The logged in user")]
    public object CurrentUser(Request request) => users.Of(authentication.User<User>());


    [Endpoint(
        "Change password",
        Description = "Replaces the password of the current user, after checking the current one. Other open sessions stay open",
        OperationId = "changePassword")]
    [NoContentResponse("The password is changed")]
    [RawResponse(
        Status = StatusCode.UnprocessableContent,
        Json = """{"error": "Wrong current password"}""",
        Description = "The current password is wrong, or the new one is invalid")]
    public async Task<Response> ChangePassword(ChangePasswordRequest request)
    {
        var user = (await User.FindAsync(CurrentUserId(authentication)))!;
        var changed = await accounts.ChangePassword(
            user,
            request.Validated<string>("current_password")!,
            request.Validated<string>("new_password")!);

        return changed
            ? Response.NoContent()
            : Response.Json(new { error = "Wrong current password" }, StatusCode.UnprocessableContent);
    }
}
