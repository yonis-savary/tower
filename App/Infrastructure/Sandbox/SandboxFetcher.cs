using Cube.Web.Http.Client;

namespace App.Infrastructure.Sandbox;

public sealed class SandboxFetcher(SandboxConfiguration configuration) : HttpFetcher
{
    // The sandbox stops a handler at its timeout: past this margin, it is not answering anymore
    const int MarginSeconds = 15;

    public override string? UnixSocketPath => configuration.SocketPath;

    public override TimeSpan Timeout => TimeSpan.FromSeconds(configuration.TimeoutSeconds + MarginSeconds);

    public override int MaxRedirections => 0;
}
