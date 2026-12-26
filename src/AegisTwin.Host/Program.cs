using System.Text.Json;
using AegisTwin.Core.Abstractions;
using AegisTwin.Gateway;
using AegisTwin.Shadow;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

var redisConnection = builder.Configuration["Redis:ConnectionString"] ?? "localhost:6379";
var mqttHost = builder.Configuration["Mqtt:Host"] ?? "localhost";
var mqttPort = builder.Configuration.GetValue("Mqtt:Port", 1883);

// Инфраструктура и сервисы
builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisConnection));
builder.Services.AddSingleton<IDeviceShadowStore, RedisDeviceShadowStore>();
builder.Services.AddSingleton<IDeviceRegistry, InMemoryDeviceRegistry>();
builder.Services.AddSingleton(new MqttGatewayOptions
{
    Host = mqttHost,
    Port = mqttPort,
    ClientId = "aegistwin-gateway"
});
builder.Services.AddSingleton<MqttGatewayService>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();


// Подключаем MQTT-шлюз при старте приложения
var gateway = app.Services.GetRequiredService<MqttGatewayService>();
await gateway.StartAsync();

// Health / Readiness пробы (по AS2: QA-05, QA-09)
app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));
app.MapGet("/readyz", async (IConnectionMultiplexer redis) =>
{
    var ping = await redis.GetDatabase().PingAsync();
    return Results.Ok(new { status = "ready", redisMs = ping.TotalMilliseconds });
});

// Список зарегистрированных устройств и их статус (online/offline)
app.MapGet("/api/devices", (IDeviceRegistry registry) => Results.Ok(registry.GetAll()));

// Получить все Device Shadow из Redis
app.MapGet("/api/shadows", async (IDeviceShadowStore store, CancellationToken ct) =>
    Results.Ok(await store.GetAllAsync(ct)));

// Получить конкретный Device Shadow
app.MapGet("/api/shadows/{deviceId}", async (string deviceId, IDeviceShadowStore store, CancellationToken ct) =>
{
    var shadow = await store.GetAsync(deviceId, ct);
    return shadow is null ? Results.NotFound() : Results.Ok(shadow);
});

// Отправить команду (обновить desired в Redis и опубликовать в MQTT)
app.MapPost("/api/shadows/{deviceId}/desired", async (
    string deviceId,
    Dictionary<string, JsonElement> patch,
    IDeviceShadowStore store,
    MqttGatewayService mqtt,
    CancellationToken ct) =>
{
    var result = await store.UpdateDesiredAsync(deviceId, patch, ct: ct);
    if (!result.Accepted)
        return Results.Conflict(result);

    await mqtt.PublishDesiredAsync(deviceId, result.Shadow.Delta, ct);
    return Results.Ok(result.Shadow);
});

app.Run();
