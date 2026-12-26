using System.Text;
using System.Text.Json;
using MQTTnet.Formatter;
using AegisTwin.Core.Abstractions;
using AegisTwin.Core.Events;
using AegisTwin.Core.Models;
using MQTTnet;
using MQTTnet.Protocol;

namespace AegisTwin.Gateway;

public sealed class MqttGatewayOptions
{
    public string Host { get; init; } = "localhost";
    public int Port { get; init; } = 1883;
    public string ClientId { get; init; } = "aegistwin-gateway";
}

/// <summary>
/// MQTTnet IoT Gateway для приема reported/LWT и отправки desired команд (AS2: QA-06, QA-08).
/// Топики:
/// - home/v1/devices/{deviceId}/reported  (JSON payload с состоянием)
/// - home/v1/devices/{deviceId}/status    ("online" / "offline" от LWT)
/// - home/v1/devices/{deviceId}/desired   (исходящая команда QoS 1)
/// </summary>
public sealed class MqttGatewayService : IAsyncDisposable
{
    private const string ReportedFilter = "home/v1/devices/+/reported";
    private const string StatusFilter = "home/v1/devices/+/status";

    private readonly MqttGatewayOptions _options;
    private readonly IDeviceShadowStore _shadowStore;
    private readonly IDeviceRegistry _registry;
    private readonly IEventPublisher? _eventPublisher;
    private readonly IMqttClient _client;

    public MqttGatewayService(
        MqttGatewayOptions options,
        IDeviceShadowStore shadowStore,
        IDeviceRegistry registry,
        IEventPublisher? eventPublisher = null)
    {
        _options = options;
        _shadowStore = shadowStore;
        _registry = registry;
        _eventPublisher = eventPublisher;

        var factory = new MqttClientFactory();
        _client = factory.CreateMqttClient();
        _client.ApplicationMessageReceivedAsync += HandleMessageAsync;
    }

    public async Task StartAsync(CancellationToken ct = default)
    {
        var clientOptions = new MqttClientOptionsBuilder()
            .WithTcpServer(_options.Host, _options.Port)
            .WithClientId(_options.ClientId)
            .WithProtocolVersion(MqttProtocolVersion.V500)
            .WithCleanSession(false)
            .Build();


        await _client.ConnectAsync(clientOptions, ct);

        await _client.SubscribeAsync(new MqttClientSubscribeOptionsBuilder()
            .WithTopicFilter(f => f.WithTopic(ReportedFilter).WithAtLeastOnceQoS())
            .WithTopicFilter(f => f.WithTopic(StatusFilter).WithAtLeastOnceQoS())
            .Build(), ct);
    }

    public async Task PublishDesiredAsync(
        string deviceId,
        IReadOnlyDictionary<string, JsonElement> payload,
        CancellationToken ct = default)
    {
        var topic = $"home/v1/devices/{deviceId}/desired";
        var json = JsonSerializer.Serialize(payload);

        var message = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(json)
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .WithRetainFlag(true)
            .Build();

        await _client.PublishAsync(message, ct);
    }

    private async Task HandleMessageAsync(MqttApplicationMessageReceivedEventArgs args)
    {
        var topic = args.ApplicationMessage.Topic;
        var parts = topic.Split('/', StringSplitOptions.RemoveEmptyEntries);

        // Ожидаем: home / v1 / devices / {deviceId} / {channel}
        if (parts.Length != 5 || parts[0] != "home" || parts[1] != "v1" || parts[2] != "devices")
            return;

        var deviceId = parts[3];
        var channel = parts[4];
        var rawPayload = Encoding.UTF8.GetString(args.ApplicationMessage.Payload);

        if (channel == "status")
        {
            var status = rawPayload.Trim().Equals("online", StringComparison.OrdinalIgnoreCase)
                ? DeviceConnectionStatus.Online
                : DeviceConnectionStatus.Offline;

            _registry.SetStatus(deviceId, status);

            if (_eventPublisher is not null)
            {
                await _eventPublisher.PublishAsync(
                    new DeviceStatusChangedEvent(deviceId, status, DateTimeOffset.UtcNow));
            }
            return;
        }

        if (channel == "reported")
        {
            try
            {
                var patch = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(rawPayload);
                if (patch is null)
                    return;

                _registry.SetStatus(deviceId, DeviceConnectionStatus.Online);
                var result = await _shadowStore.UpdateReportedAsync(deviceId, patch);

                if (result.Accepted && _eventPublisher is not null)
                {
                    await _eventPublisher.PublishAsync(new ShadowUpdatedEvent(
                        DeviceId: deviceId,
                        Shadow: result.Shadow,
                        HasDeltaChanged: result.Shadow.Delta.Count > 0,
                        OccurredAt: DateTimeOffset.UtcNow));
                }
            }
            catch (JsonException)
            {
                // Невалидный JSON отбрасываем чисто, не загрязняя Redis shadow (QA-08)
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_client.IsConnected)
            await _client.DisconnectAsync();

        _client.Dispose();
    }
}
