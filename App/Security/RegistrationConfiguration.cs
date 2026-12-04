using Cube.Env.Configuration;

namespace App.Security;

public sealed class RegistrationConfiguration(bool open = false) : ConfigurationElement<RegistrationConfiguration>
{
    public bool Open { get; } = open;
}
