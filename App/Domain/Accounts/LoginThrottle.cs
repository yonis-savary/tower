using System.Security.Cryptography;
using System.Text;

namespace App.Domain.Accounts;

// Per account from one address, and per address whatever the account: guessing across many accounts slows down too
public sealed class LoginThrottle(LoginAccountRateLimiter accounts, LoginAddressRateLimiter addresses)
{
    // Zero when a login may already be tried
    public async Task<TimeSpan> BlockedFor(string email, string? address)
    {
        var account = await accounts.AvailableInAsync(AccountKey(email, address));
        var fromAddress = await addresses.AvailableInAsync(AddressKey(address));
        return account > fromAddress ? account : fromAddress;
    }


    public async Task Failed(string email, string? address)
    {
        await accounts.AttemptAsync(AccountKey(email, address));
        await addresses.AttemptAsync(AddressKey(address));
    }


    public Task Succeeded(string email, string? address) => accounts.ClearAsync(AccountKey(email, address));


    static string AccountKey(string email, string? address) => Sha256($"{email.Trim().ToLowerInvariant()}|{address}");


    static string AddressKey(string? address) => Sha256(address ?? "");


    static string Sha256(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
