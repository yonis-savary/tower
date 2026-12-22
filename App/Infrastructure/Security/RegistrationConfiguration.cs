using Cube.Env.Configuration;

namespace App.Infrastructure.Security;

public sealed class RegistrationConfiguration(bool open = false) : ConfigurationElement<RegistrationConfiguration>
{
    public bool Open { get; } = open;
}
