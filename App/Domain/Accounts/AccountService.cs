using App.Infrastructure.Security;
using App.Models;
using Cube.Security.Providers;

namespace App.Domain.Accounts;

public sealed class AccountService
{
    // false when the current password is wrong
    public async Task<bool> ChangePassword(User user, string currentPassword, string newPassword)
    {
        if (await new ActiveUserAuthentication().AttemptAsync(user.Email, currentPassword) is null)
            return false;

        user.PasswordHash = PasswordAuthentication.HashPassword(newPassword);
        await user.SaveAsync();
        return true;
    }
}
