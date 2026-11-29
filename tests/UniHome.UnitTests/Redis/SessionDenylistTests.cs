using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UniHome.Application.Identity.Abstractions;
using UniHome.Infrastructure;
using UniHome.Infrastructure.Redis;

namespace UniHome.UnitTests.Redis;

public sealed class SessionDenylistTests
{
    private sealed class MockHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public MockHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(_handler(request));
    }

    [Fact]
    public async Task InMemory_DenyAsync_LuegoCheckAsync_DevuelveBlocked()
    {
        var denylist = new InMemorySessionDenylist();
        var sessionId = Guid.NewGuid();

        Assert.Equal(
            SessionDenialStatus.NotDenied,
            await denylist.CheckAsync(sessionId));

        await denylist.DenyAsync(sessionId, TimeSpan.FromMinutes(5));

        Assert.Equal(
            SessionDenialStatus.Blocked,
            await denylist.CheckAsync(sessionId));
    }

    [Fact]
    public async Task InMemory_TtlVencido_DejaDeEstarBlocked()
    {
        var denylist = new InMemorySessionDenylist();
        var sessionId = Guid.NewGuid();

        await denylist.DenyAsync(sessionId, TimeSpan.FromMilliseconds(-1));

        Assert.Equal(
            SessionDenialStatus.NotDenied,
            await denylist.CheckAsync(sessionId));
    }

    [Fact]
    public async Task InMemory_GuidVacio_NoHaceNadaYDevuelveNotDenied()
    {
        var denylist = new InMemorySessionDenylist();

        await denylist.DenyAsync(Guid.Empty, TimeSpan.FromMinutes(5));

        Assert.Equal(
            SessionDenialStatus.NotDenied,
            await denylist.CheckAsync(Guid.Empty));
    }

    [Fact]
    public async Task Redis_DenyAsync_EnviaSetConExYClavePrefijada()
    {
        var sessionId = Guid.NewGuid();
        var options = Options.Create(new RedisOptions
        {
            Enabled = true,
            RestUrl = "https://mock-upstash.io",
            RestToken = "mock-token"
        });

        HttpRequestMessage? captured = null;
        string? body = null;
        var handler = new MockHttpMessageHandler(request =>
        {
            captured = request;
            body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { result = "OK" }))
            };
        });

        using var httpClient = new HttpClient(handler);
        using var denylist = new RedisSessionDenylist(
            options,
            NullLogger<RedisSessionDenylist>.Instance,
            httpClient);

        await denylist.DenyAsync(sessionId, TimeSpan.FromMinutes(60));

        Assert.NotNull(captured);
        Assert.Equal("Bearer", captured!.Headers.Authorization?.Scheme);
        Assert.Equal("mock-token", captured.Headers.Authorization?.Parameter);

        var payload = JsonSerializer.Deserialize<string[]>(body!)!;
        Assert.Equal("SET", payload[0]);
        Assert.Equal($"denylist:sid:{sessionId:N}", payload[1]);
        Assert.Equal("1", payload[2]);
        Assert.Equal("EX", payload[3]);
        Assert.Equal("3600", payload[4]);
    }

    [Fact]
    public async Task Redis_CheckAsync_ExistsUno_DevuelveBlocked()
    {
        var sessionId = Guid.NewGuid();
        var options = Options.Create(new RedisOptions
        {
            Enabled = true,
            RestUrl = "https://mock-upstash.io",
            RestToken = "mock-token"
        });

        var handler = new MockHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { result = 1 }))
            });

        using var httpClient = new HttpClient(handler);
        using var denylist = new RedisSessionDenylist(
            options,
            NullLogger<RedisSessionDenylist>.Instance,
            httpClient);

        Assert.Equal(
            SessionDenialStatus.Blocked,
            await denylist.CheckAsync(sessionId));
    }

    [Fact]
    public async Task Redis_CheckAsync_ExistsCero_DevuelveNotDenied()
    {
        var sessionId = Guid.NewGuid();
        var options = Options.Create(new RedisOptions
        {
            Enabled = true,
            RestUrl = "https://mock-upstash.io",
            RestToken = "mock-token"
        });

        var handler = new MockHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { result = 0 }))
            });

        using var httpClient = new HttpClient(handler);
        using var denylist = new RedisSessionDenylist(
            options,
            NullLogger<RedisSessionDenylist>.Instance,
            httpClient);

        Assert.Equal(
            SessionDenialStatus.NotDenied,
            await denylist.CheckAsync(sessionId));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Redis_CheckAsync_FallaDeRedis_DevuelveUnavailable(HttpStatusCode statusCode)
    {
        // Redis no disponible no es "sid no bloqueado": el middleware JWT debe
        // validar la sesión durable en MongoDB y, si esta también falla, 503.
        var sessionId = Guid.NewGuid();
        var options = Options.Create(new RedisOptions
        {
            Enabled = true,
            RestUrl = "https://mock-upstash.io",
            RestToken = "mock-token",
            MaxAttempts = 1
        });

        var handler = new MockHttpMessageHandler(_ => new HttpResponseMessage(statusCode));

        using var httpClient = new HttpClient(handler);
        using var denylist = new RedisSessionDenylist(
            options,
            NullLogger<RedisSessionDenylist>.Instance,
            httpClient);

        Assert.Equal(
            SessionDenialStatus.Unavailable,
            await denylist.CheckAsync(sessionId));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Redis_DenyAsync_FallaDeRedis_NoLanzaYCheckQuedaUnavailable(HttpStatusCode statusCode)
    {
        // La revocación durable ya está en MongoDB. La escritura Redis es una
        // caché best-effort; si falla, la siguiente consulta no debe fingir un
        // "no bloqueado", sino devolver Unavailable para validar la sesión durable.
        var sessionId = Guid.NewGuid();
        var options = Options.Create(new RedisOptions
        {
            Enabled = true,
            RestUrl = "https://mock-upstash.io",
            RestToken = "mock-token",
            MaxAttempts = 1
        });

        var handler = new MockHttpMessageHandler(_ => new HttpResponseMessage(statusCode));

        using var httpClient = new HttpClient(handler);
        using var denylist = new RedisSessionDenylist(
            options,
            NullLogger<RedisSessionDenylist>.Instance,
            httpClient);

        await denylist.DenyAsync(sessionId, TimeSpan.FromMinutes(60));

        Assert.Equal(
            SessionDenialStatus.Unavailable,
            await denylist.CheckAsync(sessionId));
    }

    [Fact]
    public async Task Redis_SinCredenciales_NoLanzaYDevuelveUnavailable()
    {
        var sessionId = Guid.NewGuid();
        var options = Options.Create(new RedisOptions
        {
            Enabled = true,
            RestUrl = string.Empty,
            RestToken = string.Empty
        });

        using var denylist = new RedisSessionDenylist(
            options,
            NullLogger<RedisSessionDenylist>.Instance,
            new HttpClient());

        await denylist.DenyAsync(sessionId, TimeSpan.FromMinutes(60));

        Assert.Equal(
            SessionDenialStatus.Unavailable,
            await denylist.CheckAsync(sessionId));
    }

    [Fact]
    public async Task Redis_GuidVacio_NoEnviaComandoYDevuelveNotDenied()
    {
        var calls = 0;
        var options = Options.Create(new RedisOptions
        {
            Enabled = true,
            RestUrl = "https://mock-upstash.io",
            RestToken = "mock-token"
        });

        var handler = new MockHttpMessageHandler(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { result = 1 }))
            };
        });

        using var httpClient = new HttpClient(handler);
        using var denylist = new RedisSessionDenylist(
            options,
            NullLogger<RedisSessionDenylist>.Instance,
            httpClient);

        await denylist.DenyAsync(Guid.Empty, TimeSpan.FromMinutes(60));
        var status = await denylist.CheckAsync(Guid.Empty);

        Assert.Equal(SessionDenialStatus.NotDenied, status);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void DependencyInjection_EnDevelopmentSinRedis_RegistraDenylistEnMemoria()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Redis:Enabled"] = "false" })
            .Build();

        services.AddInfrastructure(configuration, isDevelopment: true);
        var provider = services.BuildServiceProvider();

        Assert.IsType<InMemorySessionDenylist>(provider.GetRequiredService<ISessionDenylist>());
    }

    [Fact]
    public void DependencyInjection_ConRedisHabilitado_RegistraDenylistDeRedis()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Redis:Enabled"] = "true",
                ["Redis:RestUrl"] = "https://mock-upstash.io",
                ["Redis:RestToken"] = "mock-token"
            })
            .Build();

        services.AddLogging();
        services.AddInfrastructure(configuration, isDevelopment: true);
        var provider = services.BuildServiceProvider();

        Assert.IsType<RedisSessionDenylist>(provider.GetRequiredService<ISessionDenylist>());
    }
}
