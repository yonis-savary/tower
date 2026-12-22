using Cube.Env.Configuration;

namespace App.Domain.AccessKeys.Connector;

// `archivePath` is built into the image; `allowNextEvents` lets a connector answer with the `next` events to trigger
public sealed class ConnectorConfiguration(
    string archivePath = "/opt/tower/tower-connector.pyz",
    bool allowNextEvents = true)
    : ConfigurationElement<ConnectorConfiguration>
{
    public string ArchivePath { get; } = archivePath;

    public bool AllowNextEvents { get; } = allowNextEvents;
}
