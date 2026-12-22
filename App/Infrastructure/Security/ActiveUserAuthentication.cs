using App.Models;
using Cube.Data.Models;
using Cube.Security.Providers;

namespace App.Infrastructure.Security;

// Re-implements IVerifiesCredentials: PasswordAuthentication.Attempt() is not virtual
public sealed class ActiveUserAuthentication()
    : PasswordAuthentication(typeof(User), ["email"], "password_hash"), IVerifiesCredentials
{
    public new Model? Attempt(string identifier, string? password = null) =>
        OnlyActive(
            base.Attempt(identifier, password) ?? Rehashed(User.FindWhere(ByEmail(identifier)), password)?.Save());


    public new async Task<Model?> AttemptAsync(string identifier, string? password = null) =>
        OnlyActive(
            await base.AttemptAsync(identifier, password)
            ?? (Rehashed(await User.FindWhereAsync(ByEmail(identifier)), password) is { } user
                ? await user.SaveAsync()
                : null));


    protected override async ValueTask<Model?> UserByIdCore(bool async, object id) =>
        OnlyActive(await base.UserByIdCore(async, id));


    static Dictionary<string, object?> ByEmail(string email) => new() { ["email"] = email };


    // Accounts kept from the PHP application hold a bcrypt hash, replaced by the current hasher once it verifies
    static User? Rehashed(User? user, string? password)
    {
        if (user?.PasswordHash is not { } hash || !hash.StartsWith("$2")
                                               || !BCrypt.Net.BCrypt.Verify(password ?? "", hash))
            return null;

        user.PasswordHash = HashPassword(password ?? "");
        return user;
    }


    Model? OnlyActive(Model? user) => user is User { DisabledAt: null } ? WithoutCredentials(user) : null;
}
