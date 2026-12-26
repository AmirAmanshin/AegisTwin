using System.Text.Json;
using AegisTwin.Core.Models;

namespace AegisTwin.Core.Events;

public interface IAutomationEvent
{
    DateTimeOffset OccurredAt { get; }
    int HopCount { get; }
}

/// <summary>
/// Публикуется, когда изменилось reported, desired или delta состояние тени устройства.
/// </summary>
public sealed record ShadowUpdatedEvent(
    string DeviceId,
    DeviceShadow Shadow,
    bool HasDeltaChanged,
    DateTimeOffset OccurredAt,
    int HopCount = 0) : IAutomationEvent;

/// <summary>
/// Команда на отправку в MQTT-топик устройства (обычно формируется из Delta).
/// </summary>
public sealed record CommandDispatchEvent(
    string DeviceId,
    IReadOnlyDictionary<string, JsonElement> Payload,
    long ExpectedVersion,
    DateTimeOffset OccurredAt,
    int HopCount = 0) : IAutomationEvent;

/// <summary>
/// Событие смены статуса устройства (например, по MQTT LWT).
/// </summary>
public sealed record DeviceStatusChangedEvent(
    string DeviceId,
    DeviceConnectionStatus Status,
    DateTimeOffset OccurredAt,
    int HopCount = 0) : IAutomationEvent;
