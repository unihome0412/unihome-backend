using UniHome.Application.Abstractions.RateLimiting;
using UniHome.Application.Common;
using UniHome.Application.Devices;
using UniHome.Domain.Devices;
using UniHome.Infrastructure.Redis;
using UniHome.UnitTests.TestSupport;

namespace UniHome.UnitTests.Application;

public sealed class RegisterPushTokenServiceTests
{
    private const string Token = "ExponentPushToken[abc123]";
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private sealed class AlwaysUnavailableRateLimiter : IDistributedRateLimiter
    {
        public Task<RateLimiterReadiness> CheckReadinessAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(RateLimiterReadiness.Unavailable());

        public Task<RateLimitResult> CheckAndIncrementAsync(
            string partitionKey,
            int permitLimit,
            TimeSpan window,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(RateLimitResult.ServiceUnavailable("no disponible"));
    }

    private static RegisterPushTokenService CreateService(
        FakeDevicePushTokenRepository tokens,
        IDistributedRateLimiter? rateLimiter = null,
        DateTimeOffset? now = null) =>
        new(tokens, rateLimiter ?? new InMemoryDistributedRateLimiter(new FixedClock(Now)), new FixedClock(now ?? Now));

    [Fact]
    public async Task Register_TokenValido_LoGuardaParaLaCuenta()
    {
        var tokens = new FakeDevicePushTokenRepository();
        var accountId = Guid.NewGuid();

        var result = await CreateService(tokens).RegisterAsync(accountId, $"  {Token}  ", "android");

        Assert.Equal(OperationStatus.Success, result.Status);
        var stored = Assert.Single(tokens.Items.Values);
        Assert.Equal(Token, stored.Token);
        Assert.Equal(accountId, stored.AccountId);
        Assert.Equal(PushPlatform.Android, stored.Platform);
        Assert.Equal(Now, stored.UpdatedAt);
    }

    [Fact]
    public async Task Register_MismoTokenConOtraCuenta_LoReasigna()
    {
        var tokens = new FakeDevicePushTokenRepository();
        var firstAccount = Guid.NewGuid();
        var secondAccount = Guid.NewGuid();

        await CreateService(tokens).RegisterAsync(firstAccount, Token, "android");
        var result = await CreateService(tokens, now: Now.AddMinutes(5)).RegisterAsync(secondAccount, Token, "ios");

        Assert.Equal(OperationStatus.Success, result.Status);
        var stored = Assert.Single(tokens.Items.Values);
        Assert.Equal(secondAccount, stored.AccountId);
        Assert.Equal(PushPlatform.Ios, stored.Platform);
        Assert.Empty(await tokens.ListByAccountAsync(firstAccount));
    }

    [Fact]
    public async Task Register_SuperaElTopePorCuenta_BorraLosMasAntiguos()
    {
        var tokens = new FakeDevicePushTokenRepository();
        var accountId = Guid.NewGuid();
        var otherAccount = Guid.NewGuid();
        await tokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[ajeno]", otherAccount, PushPlatform.Android, Now.AddDays(-30)));

        for (var i = 0; i < RegisterPushTokenService.MaxTokensPerAccount; i++)
        {
            await tokens.UpsertAsync(DevicePushToken.Create(
                $"ExponentPushToken[viejo{i}]", accountId, PushPlatform.Android, Now.AddDays(-10 + i)));
        }

        var result = await CreateService(tokens).RegisterAsync(accountId, Token, "android");

        Assert.Equal(OperationStatus.Success, result.Status);
        var owned = await tokens.ListByAccountAsync(accountId);
        Assert.Equal(RegisterPushTokenService.MaxTokensPerAccount, owned.Count);
        Assert.Contains(owned, item => item.Token == Token);
        Assert.DoesNotContain(owned, item => item.Token == "ExponentPushToken[viejo0]");
        Assert.Single(await tokens.ListByAccountAsync(otherAccount));
    }

    [Theory]
    [InlineData(null, "android", "token")]
    [InlineData("", "android", "token")]
    [InlineData("no-es-un-token", "android", "token")]
    [InlineData(Token, null, "plataforma")]
    [InlineData(Token, "web", "plataforma")]
    public async Task Register_EntradaInvalida_DevuelveValidationFailedSinGuardar(
        string? token,
        string? plataforma,
        string expectedField)
    {
        var tokens = new FakeDevicePushTokenRepository();

        var result = await CreateService(tokens).RegisterAsync(Guid.NewGuid(), token, plataforma);

        Assert.Equal(OperationStatus.ValidationFailed, result.Status);
        Assert.Contains(expectedField, result.ValidationErrors.Keys);
        Assert.Empty(tokens.Items);
    }

    [Fact]
    public async Task Register_ExcedeElLimiteDeFrecuencia_DevuelveRateLimited()
    {
        var tokens = new FakeDevicePushTokenRepository();
        var service = CreateService(tokens);
        var accountId = Guid.NewGuid();

        for (var i = 0; i < RegisterPushTokenService.RegistrationsPerWindow; i++)
        {
            var allowed = await service.RegisterAsync(accountId, Token, "android");
            Assert.Equal(OperationStatus.Success, allowed.Status);
        }

        var result = await service.RegisterAsync(accountId, Token, "android");

        Assert.Equal(OperationStatus.RateLimited, result.Status);
    }

    [Fact]
    public async Task Register_AlmacenDeLimiteNoDisponible_PermiteElRegistro()
    {
        var tokens = new FakeDevicePushTokenRepository();

        var result = await CreateService(tokens, new AlwaysUnavailableRateLimiter())
            .RegisterAsync(Guid.NewGuid(), Token, "ios");

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Single(tokens.Items);
    }

    [Fact]
    public async Task Unregister_TokenPropio_LoBorra()
    {
        var tokens = new FakeDevicePushTokenRepository();
        var accountId = Guid.NewGuid();
        await tokens.UpsertAsync(DevicePushToken.Create(Token, accountId, PushPlatform.Android, Now));

        var result = await new UnregisterPushTokenService(tokens).UnregisterAsync(accountId, Token);

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Empty(tokens.Items);
    }

    [Fact]
    public async Task Unregister_TokenDeOtraCuenta_NoLoBorraYRespondeIgual()
    {
        var tokens = new FakeDevicePushTokenRepository();
        var owner = Guid.NewGuid();
        await tokens.UpsertAsync(DevicePushToken.Create(Token, owner, PushPlatform.Android, Now));

        var result = await new UnregisterPushTokenService(tokens).UnregisterAsync(Guid.NewGuid(), Token);

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(owner, Assert.Single(tokens.Items.Values).AccountId);
    }

    [Fact]
    public async Task Unregister_TokenInexistente_EsIdempotente()
    {
        var tokens = new FakeDevicePushTokenRepository();

        var result = await new UnregisterPushTokenService(tokens).UnregisterAsync(Guid.NewGuid(), Token);

        Assert.Equal(OperationStatus.Success, result.Status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no-es-un-token")]
    public async Task Unregister_TokenInvalido_DevuelveValidationFailed(string? token)
    {
        var result = await new UnregisterPushTokenService(new FakeDevicePushTokenRepository())
            .UnregisterAsync(Guid.NewGuid(), token);

        Assert.Equal(OperationStatus.ValidationFailed, result.Status);
        Assert.Contains("token", result.ValidationErrors.Keys);
    }
}
