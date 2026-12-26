namespace AegisTwin.Core.Models;

public enum DeviceConnectionStatus
{
    Unknown = 0,
    Online = 1,
    Offline = 2
}

public sealed record DeviceInfo(
    string DeviceId,
    string DisplayName,
    string DeviceType,
    DeviceConnectionStatus Status = DeviceConnectionStatus.Unknown,
    DateTimeOffset? LastSeenAt = null);
