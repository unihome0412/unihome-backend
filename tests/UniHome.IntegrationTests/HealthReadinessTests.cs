using System.Net;
using System.Text.Json;
using UniHome.Application.Abstractions.RateLimiting;
using UniHome.Application.Abstractions.Storage;

namespace UniHome.IntegrationTests;

/// <summary>
/// Separa las tres semánticas operativas: proceso vivo, MongoDB obligatorio para
/// autenticación y Redis como dependencia degradada del rate limiting. Redis no
/// debe retirar la réplica del balanceo mientras MongoDB y las operaciones seguras
/// sigan disponibles.
/// </summary>
public sealed class HealthReadinessTests : IClassFixture<HealthReadyApiFactory>
{
    private readonly HealthReadyApiFactory _factory;
    private readonly HttpClient _client;

    public HealthReadinessTests(HealthReadyApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _factory.RedisProbe.Next = RateLimiterReadiness.Ready();
        _factory.StorageProbe.Next = StorageReadiness.Ready();
    }

    [Fact]
    public async Task Ready_ConMongoDisponible_Devuelve200EIncluyeSoloStorage()
    {
        using var response = await _client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;

        Assert.Equal("Healthy", root.GetProperty("status").GetString());
        var checks = ParseChecks(root);
        Assert.Equal("Healthy", checks["storage"].GetProperty("status").GetString());
        Assert.DoesNotContain("redis", checks.Keys);
    }

    [Fact]
    public async Task Ready_ConRedisCaido_Sigue200PorqueMongoEsLaDependenciaObligatoria()
    {
        _factory.RedisProbe.Next = RateLimiterReadiness.Unavailable(
            "El control de tasa distribuido no está disponible.");

        using var response = await _client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var checks = ParseChecks(document.RootElement);

        Assert.Equal("Healthy", checks["storage"].GetProperty("status").GetString());
        Assert.DoesNotContain("redis", checks.Keys);
    }

    [Fact]
    public async Task Degraded_ConRedisCaido_Devuelve503SinFiltrarCredenciales()
    {
        _factory.RedisProbe.Next = RateLimiterReadiness.Unavailable(
            "El control de tasa distribuido no está disponible.");

        using var response = await _client.GetAsync("/health/degraded");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;

        Assert.Equal("Unhealthy", root.GetProperty("status").GetString());
        var checks = ParseChecks(root);
        Assert.Equal("Unhealthy", checks["redis"].GetProperty("status").GetString());
        Assert.DoesNotContain("storage", checks.Keys);

        Assert.DoesNotContain("upstash", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("mock-upstash", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Degraded_ConRedisDisponible_Devuelve200()
    {
        using var response = await _client.GetAsync("/health/degraded");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var checks = ParseChecks(document.RootElement);

        Assert.Equal("Healthy", checks["redis"].GetProperty("status").GetString());
        Assert.DoesNotContain("storage", checks.Keys);
    }

    [Fact]
    public async Task Ready_ConMongoCaido_Devuelve503AunqueRedisEsteSano()
    {
        _factory.StorageProbe.Next = StorageReadiness.Unavailable(
            "Almacenamiento no disponible.");

        using var response = await _client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var checks = ParseChecks(document.RootElement);

        Assert.Equal("Unhealthy", checks["storage"].GetProperty("status").GetString());
        Assert.DoesNotContain("redis", checks.Keys);
    }

    [Fact]
    public async Task Degraded_TrasRecuperacionDeRedis_VuelveA200()
    {
        _factory.RedisProbe.Next = RateLimiterReadiness.Unavailable(
            "Redis no respondió dentro del tiempo límite.");

        using var unavailable = await _client.GetAsync("/health/degraded");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);

        _factory.RedisProbe.Next = RateLimiterReadiness.Ready();

        using var recovered = await _client.GetAsync("/health/degraded");
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);

        using var document = JsonDocument.Parse(await recovered.Content.ReadAsStringAsync());
        Assert.Equal("Healthy", document.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Live_NoEvaluaRedisNiMongo()
    {
        _factory.RedisProbe.Next = RateLimiterReadiness.Unavailable(
            "Redis caído para probar liveness.");
        _factory.StorageProbe.Next = StorageReadiness.Unavailable(
            "Mongo caído para probar liveness.");

        using var response = await _client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var checks = ParseChecks(document.RootElement);

        Assert.True(checks.ContainsKey("self"));
        Assert.DoesNotContain("redis", checks.Keys);
        Assert.DoesNotContain("storage", checks.Keys);
    }

    private static Dictionary<string, JsonElement> ParseChecks(JsonElement root) =>
        root.GetProperty("checks")
            .EnumerateArray()
            .ToDictionary(
                entry => entry.GetProperty("name").GetString()!,
                entry => entry,
                StringComparer.Ordinal);
}
