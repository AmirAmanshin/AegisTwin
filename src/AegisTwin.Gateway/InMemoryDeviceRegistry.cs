using System.Collections.Concurrent;
using AegisTwin.Core.Abstractions;
using AegisTwin.Core.Models;

namespace AegisTwin.Gateway;

public sealed class InMemoryDeviceRegistry : IDeviceRegistry
{
    private readonly ConcurrentDictionary<string, DeviceInfo> _devices = new(StringComparer.Ordinal);

    public void Register(DeviceInfo device) => _devices[device.DeviceId] = device;

    public DeviceInfo? Get(string deviceId) =>
        _devices.TryGetValue(deviceId, out var device) ? device : null;

    public IReadOnlyCollection<DeviceInfo> GetAll() => _devices.Values.ToArray();

    public bool Remove(string deviceId) => _devices.TryRemove(deviceId, out _);

    public void SetStatus(string deviceId, DeviceConnectionStatus status)
    {
        _devices.AddOrUpdate(
            deviceId,
            id => new DeviceInfo(
                DeviceId: id,
                DisplayName: id,
                DeviceType: "unknown",
                Status: status,
                LastSeenAt: DateTimeOffset.UtcNow),
            (_, existing) => existing with
            {
                Status = status,
                LastSeenAt = DateTimeOffset.UtcNow
            });
    }
}
