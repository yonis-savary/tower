using Cube.Env.Configuration;

namespace App.Infrastructure.Push;

// The VAPID keys Tower signs its push notifications with, base64url as `app:push-keys` prints them. Changing them
// invalidates every subscription. `subject` is how a push service reaches the administrator: mailto: or https:
public sealed class PushConfiguration(string? publicKey = null, string? privateKey = null, string? subject = null)
    : ConfigurationElement<PushConfiguration>
{
    public string? PublicKey { get; } = publicKey;

    public string? PrivateKey { get; } = privateKey;

    public string? Subject { get; } = subject;

    public bool IsEnabled =>
        !string.IsNullOrEmpty(PublicKey) && !string.IsNullOrEmpty(PrivateKey)
                                         && !string.IsNullOrEmpty(Subject);
}
