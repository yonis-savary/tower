using App.Models;
using Cube.Security;
using Cube.Web;
using Cube.Web.Http;
using Cube.Web.OpenApi.Attributes;

namespace App.Middlewares;

[RawResponse(
    Status = StatusCode.Unauthorized,
    Json = """{"error": "Authentication required"}""",
    Description = "No active session")]
public sealed class IsAuthenticated(Authentication authentication) : IRouteMiddleware
{
    public async Task<Response> Handle(Request request, Func<Request, Task<Response>> next)
    {
        if (!authentication.IsLogged())
            return Refused();

        // The session keeps the user of its login: a user disabled since is only known to the database
        if (await User.FindAsync(authentication.UserId()) is not { DisabledAt: null })
        {
            authentication.Logout();
            return Refused();
        }

        return await next(request);
    }


    static Response Refused() => Response.Json(new { error = "Authentication required" }, StatusCode.Unauthorized);
}
