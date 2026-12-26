using System.Text.Json;

namespace AegisTwin.Core.Models;

/// <summary>
/// Локальный Device Shadow (Digital Twin) с оптимистичным версионированием.
/// </summary>
public sealed record DeviceShadow
{
    public required string DeviceId { get; init; }

    /// <summary>
    /// Монотонно возрастающая версия документа (защита от гонок и устаревших сообщений).
    /// </summary>
    public long Version { get; init; }

    /// <summary>
    /// Желаемое состояние (команда от правил или пользователя).
    /// </summary>
    public IReadOnlyDictionary<string, JsonElement> Desired { get; init; }
        = new Dictionary<string, JsonElement>();

    /// <summary>
    /// Подтвержденное фактическое состояние, пришедшее от устройства (например, ESP32).
    /// </summary>
    public IReadOnlyDictionary<string, JsonElement> Reported { get; init; }
        = new Dictionary<string, JsonElement>();

    /// <summary>
    /// Вычисляемая разница: ключи из Desired, которые отсутствуют или отличаются в Reported.
    /// </summary>
    public IReadOnlyDictionary<string, JsonElement> Delta { get; init; }
        = new Dictionary<string, JsonElement>();

    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record ShadowUpdateResult(
    bool Accepted,
    DeviceShadow Shadow,
    string? RejectReason = null);
