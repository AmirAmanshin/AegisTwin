using System.Text.Json;
using AegisTwin.Core.Abstractions;
using AegisTwin.Core.Models;
using StackExchange.Redis;

namespace AegisTwin.Shadow;

/// <summary>
/// Реализация хранилища Device Shadow поверх Redis Hashes (AS2: QA-02, QA-06, QA-11).
/// Ключ: shadow:{deviceId}
/// Поля hash: version, desired, reported, delta, updatedAt
/// </summary>
public sealed class RedisDeviceShadowStore : IDeviceShadowStore
{
    private const string KeyPrefix = "shadow:";
    private const string IndexKey = "shadow:index";

    private readonly IDatabase _db;
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    public RedisDeviceShadowStore(IConnectionMultiplexer redis)
    {
        _db = redis.GetDatabase();
    }

    public async Task<DeviceShadow?> GetAsync(string deviceId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var entries = await _db.HashGetAllAsync(GetKey(deviceId));
        if (entries.Length == 0)
            return null;

        return Deserialize(deviceId, entries);
    }

    public async Task<IReadOnlyCollection<DeviceShadow>> GetAllAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var deviceIds = await _db.SetMembersAsync(IndexKey);
        var result = new List<DeviceShadow>(deviceIds.Length);

        foreach (var id in deviceIds)
        {
            if (id.IsNullOrEmpty) continue;
            var shadow = await GetAsync(id.ToString(), ct);
            if (shadow is not null)
                result.Add(shadow);
        }

        return result;
    }

    public async Task<ShadowUpdateResult> UpdateDesiredAsync(
        string deviceId,
        IReadOnlyDictionary<string, JsonElement> patch,
        long? expectedVersion = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var current = await GetAsync(deviceId, ct) ?? CreateEmpty(deviceId);

        if (expectedVersion.HasValue && current.Version != expectedVersion.Value)
        {
            return new ShadowUpdateResult(
                Accepted: false,
                Shadow: current,
                RejectReason: $"Version mismatch: expected {expectedVersion.Value}, actual {current.Version}");
        }

        var mergedDesired = Merge(current.Desired, patch);
        var delta = ComputeDelta(mergedDesired, current.Reported);

        var next = current with
        {
            Version = current.Version + 1,
            Desired = mergedDesired,
            Delta = delta,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        await SaveAsync(next);
        return new ShadowUpdateResult(Accepted: true, Shadow: next);
    }

    public async Task<ShadowUpdateResult> UpdateReportedAsync(
        string deviceId,
        IReadOnlyDictionary<string, JsonElement> patch,
        long? sourceVersion = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var current = await GetAsync(deviceId, ct) ?? CreateEmpty(deviceId);

        // Защита от устаревших / out-of-order сообщений от устройства
        if (sourceVersion.HasValue && sourceVersion.Value < current.Version)
        {
            return new ShadowUpdateResult(
                Accepted: false,
                Shadow: current,
                RejectReason: $"Stale reported version: {sourceVersion.Value} < {current.Version}");
        }

        var mergedReported = Merge(current.Reported, patch);
        var delta = ComputeDelta(current.Desired, mergedReported);

        var next = current with
        {
            Version = current.Version + 1,
            Reported = mergedReported,
            Delta = delta,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        await SaveAsync(next);
        return new ShadowUpdateResult(Accepted: true, Shadow: next);
    }

    private async Task SaveAsync(DeviceShadow shadow)
    {
        var key = GetKey(shadow.DeviceId);
        var fields = new HashEntry[]
        {
            new("version", shadow.Version),
            new("desired", JsonSerializer.Serialize(shadow.Desired, _jsonOptions)),
            new("reported", JsonSerializer.Serialize(shadow.Reported, _jsonOptions)),
            new("delta", JsonSerializer.Serialize(shadow.Delta, _jsonOptions)),
            new("updatedAt", shadow.UpdatedAt.ToUnixTimeMilliseconds())
        };

        await _db.HashSetAsync(key, fields);
        await _db.SetAddAsync(IndexKey, shadow.DeviceId);
    }

    private DeviceShadow Deserialize(string deviceId, HashEntry[] entries)
    {
        var map = entries.ToDictionary(e => e.Name.ToString(), e => e.Value);

        var version = map.TryGetValue("version", out var v) && long.TryParse(v.ToString(), out var parsed)
            ? parsed
            : 0;

        var desired = ParseDict(map.GetValueOrDefault("desired"));
        var reported = ParseDict(map.GetValueOrDefault("reported"));
        var delta = ParseDict(map.GetValueOrDefault("delta"));

        var updatedAt = map.TryGetValue("updatedAt", out var ts) && long.TryParse(ts.ToString(), out var ms)
            ? DateTimeOffset.FromUnixTimeMilliseconds(ms)
            : DateTimeOffset.UtcNow;

        return new DeviceShadow
        {
            DeviceId = deviceId,
            Version = version,
            Desired = desired,
            Reported = reported,
            Delta = delta,
            UpdatedAt = updatedAt
        };
    }

    private IReadOnlyDictionary<string, JsonElement> ParseDict(RedisValue raw)
    {
        if (raw.IsNullOrEmpty)
            return new Dictionary<string, JsonElement>();

        return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(raw.ToString(), _jsonOptions)
               ?? new Dictionary<string, JsonElement>();
    }

    private static DeviceShadow CreateEmpty(string deviceId) => new()
    {
        DeviceId = deviceId,
        Version = 0,
        UpdatedAt = DateTimeOffset.UtcNow
    };

    private static Dictionary<string, JsonElement> Merge(
        IReadOnlyDictionary<string, JsonElement> current,
        IReadOnlyDictionary<string, JsonElement> patch)
    {
        var result = new Dictionary<string, JsonElement>(current, StringComparer.Ordinal);
        foreach (var (key, value) in patch)
        {
            // Clone(), чтобы JsonElement не зависел от жизни внешнего JsonDocument
            result[key] = value.Clone();
        }
        return result;
    }

    private static Dictionary<string, JsonElement> ComputeDelta(
        IReadOnlyDictionary<string, JsonElement> desired,
        IReadOnlyDictionary<string, JsonElement> reported)
    {
        var delta = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

        foreach (var (key, desiredVal) in desired)
        {
            if (!reported.TryGetValue(key, out var reportedVal) ||
                !JsonElement.DeepEquals(desiredVal, reportedVal))
            {
                delta[key] = desiredVal.Clone();
            }
        }

        return delta;
    }

    private static string GetKey(string deviceId) => $"{KeyPrefix}{deviceId}";
}
