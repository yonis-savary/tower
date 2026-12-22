using App.Infrastructure.Push;
using Cube.Cli;

namespace App.Commands;

// Generate them once: new keys invalidate every browser subscription
public sealed class PushKeys : Command
{
    public override string Description => "Print a new pair of VAPID keys for the push notifications";


    public override int Execute(Args args)
    {
        var (publicKey, privateKey) = Vapid.CreateKeys();
        Terminal.Instance.Print($"VAPID_PUBLIC_KEY={publicKey}", $"VAPID_PRIVATE_KEY={privateKey}");
        return 0;
    }
}
