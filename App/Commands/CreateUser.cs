using System.Net.Mail;
using System.Security.Cryptography;
using App.Domain.Accounts;
using Cube.Cli;

namespace App.Commands;

public sealed class CreateUser(UserRegistration registration) : Command
{
    public override string Description =>
        "Create an account and print its temporary password (app:create-user alice@example.com)";


    public override int Execute(Args args)
    {
        var email = (args.GetValue() ?? "").Trim().ToLowerInvariant();
        if (!MailAddress.TryCreate(email, out var address) || address.Address != email)
            return Abort($"Expected an e-mail address, got [{email}]");

        var password = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12));
        if (registration.Register(email, password)
                .GetAwaiter()
                .GetResult() is null)
            return Abort($"An account already uses {email}");

        // Printed, never logged
        Terminal.Instance.Print(
            $"Account created for {email}",
            $"Temporary password : {password}",
            "Change it from the account settings after the first login");
        return 0;
    }
}
