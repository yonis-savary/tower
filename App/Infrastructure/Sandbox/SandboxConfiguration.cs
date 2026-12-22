using Cube.Env.Configuration;

namespace App.Infrastructure.Sandbox;

// The service running the live handlers, reached on its socket. Without a token they can be written, never run
public sealed class SandboxConfiguration(
    string? token = null,
    string socketPath = "/run/sandbox/sandbox.sock",
    int timeoutSeconds = 60)
    : ConfigurationElement<SandboxConfiguration>
{
    public string? Token { get; } = token;

    public string SocketPath { get; } = socketPath;

    public int TimeoutSeconds { get; } = timeoutSeconds;

    public bool IsEnabled => !string.IsNullOrEmpty(Token);
}
