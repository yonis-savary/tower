using Cube.Env.Configuration;

namespace App.Domain.AgentKit;

// The folder of the guidelines and the skills, `Agents` of the repository
public sealed class AgentKitConfiguration(string directory = "Agents") : ConfigurationElement<AgentKitConfiguration>
{
    public string Directory { get; } = Path.GetFullPath(directory);
}
