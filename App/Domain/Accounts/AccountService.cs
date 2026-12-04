using App.Models;
using Cube.Security.Providers;

namespace App.Domain.Accounts;

public sealed class AccountService
{
    // false when the current password is wrong
    public async Task<bool> ChangePassword(User user, string currentPassword, string newPassword)
    {
        if (!BCrypt.Net.BCrypt.Verify(currentPassword, user.PasswordHash))
            return false;

        user.PasswordHash = PasswordAuthentication.HashPassword(newPassword);
        await user.SaveAsync();
        return true;
    }
}
