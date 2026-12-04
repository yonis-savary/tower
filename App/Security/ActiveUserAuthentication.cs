using App.Models;
using Cube.Data.Models;
using Cube.Security.Providers;

namespace App.Security;

// Re-implements IVerifiesCredentials: PasswordAuthentication.Attempt() is not virtual
public sealed class ActiveUserAuthentication() : PasswordAuthentication(typeof(User), ["email"], "password_hash"), IVerifiesCredentials
{
    public new Model? Attempt(string identifier, string? password = null) => OnlyActive(base.Attempt(identifier, password));

    public new async Task<Model?> AttemptAsync(string identifier, string? password = null) => OnlyActive(await base.AttemptAsync(identifier, password));

    protected override async ValueTask<Model?> UserByIdCore(bool async, object id) => OnlyActive(await base.UserByIdCore(async, id));

    static Model? OnlyActive(Model? user) => user is User { DisabledAt: null } ? user : null;
}
