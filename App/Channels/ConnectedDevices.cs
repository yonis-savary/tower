using System.Collections.Concurrent;
using Cube.Core;

namespace App.Channels;

public sealed record DeviceConnection(long Workspace, ConnectedDevice Device, long Order);

// The devices connected to this process: one web instance holds every device connection
[Shared]
public sealed class ConnectedDevices(WorkspaceDevicesChannel channel) : Component<ConnectedDevices>
{
    readonly ConcurrentDictionary<Guid, DeviceConnection> connections = new();
    long lastOrder;


    public Task Add(Guid connection, long workspace, ConnectedDevice device)
    {
        connections[connection] = new DeviceConnection(workspace, device, Interlocked.Increment(ref lastOrder));
        return Publish(workspace);
    }


    public async Task<DeviceConnection?> Remove(Guid connection)
    {
        if (!connections.TryRemove(connection, out var removed))
            return null;

        await Publish(removed.Workspace);
        return removed;
    }


    public ConnectedDevice DeviceOf(Guid connection) => connections[connection].Device;


    public IReadOnlyList<ConnectedDevice> ListFor(long workspace) =>
        [.. In(workspace).Select(entry => entry.Value.Device)];


    public IReadOnlyList<Guid> ConnectionsIn(long workspace) => [.. In(workspace).Select(entry => entry.Key)];


    public IReadOnlyList<Guid> ConnectionsOf(long workspace, string uuid) =>
    [
        .. In(workspace)
            .Where(entry => entry.Value.Device.Uuid == uuid)
            .Select(entry => entry.Key)
    ];


    IEnumerable<KeyValuePair<Guid, DeviceConnection>> In(long workspace) =>
        connections
            .Where(entry => entry.Value.Workspace == workspace)
            .OrderBy(entry => entry.Value.Order);


    Task Publish(long workspace) =>
        channel.Emit(
            new
            {
                type = "devices.list",
                devices = ListFor(workspace),
            },
            workspace);
}
