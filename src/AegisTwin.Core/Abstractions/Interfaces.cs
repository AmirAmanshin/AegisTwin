using System.Text.Json;
using AegisTwin.Core.Events;
using AegisTwin.Core.Models;

namespace AegisTwin.Core.Abstractions;

/// <summary>
/// Хранилище локальных Device Shadow (в целевой архитектуре AS2 — Redis hashes с оптимистичным версионированием).
/// </summary>
public interface IDeviceShadowStore
{
    Task<DeviceShadow?> GetAsync(string deviceId, CancellationToken ct = default);
    Task<IReadOnlyCollection<DeviceShadow>> GetAllAsync(CancellationToken ct = default);

    /// <summary>
    /// Обновляет желаемое состояние (desired). Если expectedVersion задана и не совпадает — отклоняет запись.
    /// </summary>
    Task<ShadowUpdateResult> UpdateDesiredAsync(
        string deviceId,
        IReadOnlyDictionary<string, JsonElement> patch,
        long? expectedVersion = null,
        CancellationToken ct = default);

    /// <summary>
    /// Обновляет фактическое состояние (reported) от устройства и пересчитывает delta.
    /// </summary>
    Task<ShadowUpdateResult> UpdateReportedAsync(
        string deviceId,
        IReadOnlyDictionary<string, JsonElement> patch,
        long? sourceVersion = null,
        CancellationToken ct = default);
}

/// <summary>
/// Реестр зарегистрированных устройств и их статуса подключения (LWT).
/// </summary>
public interface IDeviceRegistry
{
    void Register(DeviceInfo device);
    DeviceInfo? Get(string deviceId);
    IReadOnlyCollection<DeviceInfo> GetAll();
    bool Remove(string deviceId);
    void SetStatus(string deviceId, DeviceConnectionStatus status);
}

/// <summary>
/// Порт публикации событий в асинхронную шину (в целевой архитектуре AS2 — RabbitMQ).
/// </summary>
public interface IEventPublisher
{
    ValueTask PublishAsync<TEvent>(TEvent evt, CancellationToken ct = default)
        where TEvent : IAutomationEvent;
}

/// <summary>
/// Безопасный ограниченный фасад для инъекции в Roslyn C#-скрипты (QA-03).
/// </summary>
public interface IScriptContext
{
    JsonElement? GetReported(string deviceId, string property);
    JsonElement? GetDesired(string deviceId, string property);
    Task SetDesiredAsync(string deviceId, string property, object value, CancellationToken ct = default);
}

/// <summary>
/// Порт валидации и компиляции пользовательских C#-скриптов (dry-run и worker sandbox).
/// </summary>
public interface IScriptCompiler
{
    Task<ScriptCompilationResult> ValidateAndCompileAsync(
        string ruleId,
        string sourceCode,
        CancellationToken ct = default);
}

public sealed record ScriptCompilationResult(
    bool Succeeded,
    IReadOnlyList<string> Diagnostics);

/// <summary>
/// Расширяемый контракт для типов триггеров правил (QA-07: hysteresis, timers, state change).
/// </summary>
public interface IRuleTrigger
{
    string TriggerType { get; }
    bool ShouldFire(ShadowUpdatedEvent evt);
}
