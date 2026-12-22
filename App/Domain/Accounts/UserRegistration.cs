using System.Data.Common;
using App.Domain.Workspaces;
using App.Models;
using Cube.Security.Providers;

namespace App.Domain.Accounts;

public sealed class UserRegistration(WorkspaceService workspaces)
{
    // A user with their default workspace, null when the email is already taken
    public async Task<User?> Register(string email, string password)
    {
        if (await EmailIsTaken(email))
            return null;

        if (await Save(email, password) is not { } user)
            return null;

        await workspaces.CreateDefault(user);
        return user;
    }


    static async Task<User?> Save(string email, string password)
    {
        try
        {
            return await new User
            {
                Email = email,
                PasswordHash = PasswordAuthentication.HashPassword(password),
                CreatedAt = DateTime.UtcNow,
            }.SaveAsync();
        }
        catch (DbException)
        {
            // Two simultaneous registrations: the unique index refused the second one
            if (await EmailIsTaken(email))
                return null;

            throw;
        }
    }


    static Task<bool> EmailIsTaken(string email) =>
        User.ExistsWhereAsync(new Dictionary<string, object?> { ["email"] = email });
}
