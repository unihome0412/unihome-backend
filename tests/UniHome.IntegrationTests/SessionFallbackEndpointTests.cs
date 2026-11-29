using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Identity.Sessions;
using UniHome.Domain.Accounts;
using UniHome.IntegrationTests.TestSupport;

namespace UniHome.IntegrationTests;

public sealed class SessionFallbackEndpointTests : IClassFixture<SessionFallbackApiFactory>
{
    private readonly SessionFallbackApiFactory _factory;
    private readonly HttpClient _client;

    public SessionFallbackEndpointTests(SessionFallbackApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _factory.SessionDenylist.Reset();
        _factory.SessionRepository.FailFindById = false;
        _factory.SessionRepository.ResetCounters();
    }

    [Fact]
    public async Task RedisDisponible_SesionActiva_PermiteValidandoSiempreMongo()
    {
        var session = await LoginNewAsync();
        _factory.SessionRepository.ResetCounters();

        using var response = await GetProfileAsync(session.AccessToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, _factory.SessionRepository.FindAccessStateCalls);
        Assert.Equal(0, _factory.SessionRepository.FindByIdCalls);
    }

    [Fact]
    public async Task RedisNotDenied_SesionRevocada_DeniegaPorMongo()
    {
        var session = await LoginNewAsync();
        await RevokeSessionAsync(session);

        // Redis responde NotDenied: simula clave ausente tras pérdida total.
        _factory.SessionDenylist.Status = SessionDenialStatus.NotDenied;
        _factory.SessionRepository.ResetCounters();

        using var response = await GetProfileAsync(session.AccessToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(1, _factory.SessionRepository.FindAccessStateCalls);
    }

    [Fact]
    public async Task RedisPierdeTodasLasClaves_TrasLogout_DeniegaPorMongo()
    {
        var session = await LoginNewAsync();

        using var logout = await LogoutAsync(session.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        // Pérdida total de Redis o reinicio: no queda ninguna clave de denylist.
        _factory.SessionDenylist.Reset();
        _factory.SessionRepository.ResetCounters();

        using var response = await GetProfileAsync(session.AccessToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(1, _factory.SessionRepository.FindAccessStateCalls);
    }

    [Fact]
    public async Task RedisDisponible_SesionRevocada_Deniega()
    {
        var session = await LoginNewAsync();

        using var logout = await LogoutAsync(session.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        // El propio logout valida la sesión antes de revocarla; se reinicia el
        // contador para medir solo la petición posterior.
        _factory.SessionRepository.ResetCounters();

        using var response = await GetProfileAsync(session.AccessToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(
            "Bearer",
            response.Headers.WwwAuthenticate.ToString(),
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, _factory.SessionRepository.FindAccessStateCalls);
    }

    [Fact]
    public async Task RedisNoDisponible_SesionActiva_PermiteValidandoMongo()
    {
        var session = await LoginNewAsync();
        _factory.SessionDenylist.Status = SessionDenialStatus.Unavailable;
        _factory.SessionRepository.ResetCounters();

        using var response = await GetProfileAsync(session.AccessToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, _factory.SessionRepository.FindAccessStateCalls);
    }

    [Fact]
    public async Task RedisNoDisponible_SesionRevocada_Deniega()
    {
        var session = await LoginNewAsync();
        await RevokeSessionAsync(session);

        _factory.SessionDenylist.Status = SessionDenialStatus.Unavailable;

        using var response = await GetProfileAsync(session.AccessToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(_factory.SessionRepository.FindAccessStateCalls >= 1);
    }

    [Fact]
    public async Task RedisNoDisponible_SesionInexistente_Deniega()
    {
        var account = await AuthTestHelpers.SeedAccountAsync(
            _factory,
            AuthTestHelpers.UniqueEmail());
        _factory.SessionDenylist.Status = SessionDenialStatus.Unavailable;

        var token = JwtTestTokenFactory.Create(account.Id, Guid.NewGuid());
        using var response = await GetProfileAsync(token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(_factory.SessionRepository.FindAccessStateCalls >= 1);
    }

    [Theory]
    [InlineData(AccountStatus.Suspended)]
    [InlineData(AccountStatus.Deleted)]
    public async Task RedisNoDisponible_CuentaNoActiva_DeniegaPorEstadoDurable(
        AccountStatus status)
    {
        var session = await LoginNewAsync();
        var account = await _factory.Accounts.FindByEmailAsync(EmailAddress.Create(session.Email))
            ?? throw new InvalidOperationException("La cuenta no existe.");
        await _factory.Accounts.UpdateAsync(TestAccountFactory.WithStatus(account, status));

        _factory.SessionDenylist.Status = SessionDenialStatus.Unavailable;

        using var response = await GetProfileAsync(session.AccessToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task RedisYMongoNoDisponibles_Devuelve503SinDetallesInternos()
    {
        var session = await LoginNewAsync();
        _factory.SessionDenylist.Status = SessionDenialStatus.Unavailable;
        _factory.SessionRepository.FailFindById = true;

        using var response = await GetProfileAsync(session.AccessToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        Assert.Equal(503, document.RootElement.GetProperty("status").GetInt32());
        Assert.DoesNotContain("StorageUnavailableException", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("mongodb://", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("stack", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LogoutConRedisCaido_AccessTokenSigueBloqueadoPorMongo()
    {
        var session = await LoginNewAsync();
        _factory.SessionDenylist.FailWrites = true;

        using var logout = await LogoutAsync(session.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        using var response = await GetProfileAsync(session.AccessToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task RecuperacionConRedisCaido_AccessTokenSigueBloqueadoPorMongo()
    {
        var session = await LoginNewAsync();
        using var request = await RequestPasswordResetAsync(session.Email);
        Assert.Equal(HttpStatusCode.OK, request.StatusCode);
        var resetToken = _factory.PasswordResetEmailSender.Messages
            .Last(message => message.Email == session.Email)
            .Token;

        _factory.SessionDenylist.FailWrites = true;

        using var confirm = await _client.PostAsJsonAsync(
            "/api/v1/auth/recuperacion/confirmacion",
            new { token = resetToken, nuevaContrasena = "NuevaClave1" });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        using var oldAccess = await GetProfileAsync(session.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, oldAccess.StatusCode);

        using var oldRefresh = await RefreshAsync(session.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, oldRefresh.StatusCode);
    }

    [Fact]
    public async Task RecuperacionConMultiplesSesiones_InvalidaTodosLosAccessTokens()
    {
        var first = await LoginNewAsync();
        var second = await LoginExistingAsync(first.Email);

        using var request = await RequestPasswordResetAsync(first.Email);
        Assert.Equal(HttpStatusCode.OK, request.StatusCode);
        var resetToken = _factory.PasswordResetEmailSender.Messages
            .Last(message => message.Email == first.Email)
            .Token;

        using var confirm = await _client.PostAsJsonAsync(
            "/api/v1/auth/recuperacion/confirmacion",
            new { token = resetToken, nuevaContrasena = "NuevaClave1" });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        using var firstAccess = await GetProfileAsync(first.AccessToken);
        using var secondAccess = await GetProfileAsync(second.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, firstAccess.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, secondAccess.StatusCode);

        using var firstRefresh = await RefreshAsync(first.RefreshToken);
        using var secondRefresh = await RefreshAsync(second.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, firstRefresh.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, secondRefresh.StatusCode);
    }

    [Fact]
    public async Task ReusoRefreshConRedisCaido_InvalidaFamiliaPorMongo()
    {
        var session = await LoginNewAsync();
        _factory.SessionDenylist.FailWrites = true;

        using var firstRefresh = await RefreshAsync(session.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, firstRefresh.StatusCode);
        var renewed = await AuthTestHelpers.ReadTokensAsync(firstRefresh);

        using var reused = await RefreshAsync(session.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, reused.StatusCode);

        using var originalAccess = await GetProfileAsync(session.AccessToken);
        using var renewedAccess = await GetProfileAsync(renewed.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, originalAccess.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, renewedAccess.StatusCode);
    }

    [Fact]
    public async Task RedisPierdeTodasLasClaves_TrasReusoRefresh_InvalidaFamiliaPorMongo()
    {
        var session = await LoginNewAsync();

        using var refresh = await RefreshAsync(session.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        var renewed = await AuthTestHelpers.ReadTokensAsync(refresh);

        using var reused = await RefreshAsync(session.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, reused.StatusCode);

        // Pérdida total de Redis después de la revocación.
        _factory.SessionDenylist.Reset();
        _factory.SessionRepository.ResetCounters();

        using var originalAccess = await GetProfileAsync(session.AccessToken);
        using var renewedAccess = await GetProfileAsync(renewed.AccessToken);

        Assert.Equal(HttpStatusCode.Unauthorized, originalAccess.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, renewedAccess.StatusCode);
        Assert.True(_factory.SessionRepository.FindAccessStateCalls >= 2);
    }

    [Fact]
    public async Task OtraSesionLegitimaConservaAccesoTrasReusoConRedisCaido()
    {
        var first = await LoginNewAsync();
        var second = await LoginExistingAsync(first.Email);
        _factory.SessionDenylist.FailWrites = true;

        using var refresh = await RefreshAsync(first.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        using var reused = await RefreshAsync(first.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, reused.StatusCode);

        using var otherProfile = await GetProfileAsync(second.AccessToken);
        Assert.Equal(HttpStatusCode.OK, otherProfile.StatusCode);

        using var otherRefresh = await RefreshAsync(second.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, otherRefresh.StatusCode);
    }

    [Fact]
    public async Task RotacionConcurrenteConRedisCaido_NoAbreVentanaDeAcceso()
    {
        var session = await LoginNewAsync();
        _factory.SessionDenylist.FailWrites = true;

        var first = RefreshAsync(session.RefreshToken);
        var second = RefreshAsync(session.RefreshToken);
        using var firstResponse = await first;
        using var secondResponse = await second;

        var statuses = new[] { firstResponse.StatusCode, secondResponse.StatusCode };
        Assert.Contains(HttpStatusCode.OK, statuses);
        Assert.Contains(HttpStatusCode.Unauthorized, statuses);

        var winner = firstResponse.StatusCode == HttpStatusCode.OK
            ? firstResponse
            : secondResponse;
        var winnerTokens = await AuthTestHelpers.ReadTokensAsync(winner);

        using var winnerAccess = await GetProfileAsync(winnerTokens.AccessToken);
        using var originalAccess = await GetProfileAsync(session.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, winnerAccess.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, originalAccess.StatusCode);
    }

    [Fact]
    public async Task SolicitudesConcurrentesSesionActiva_TodasValidanEnMongo()
    {
        var session = await LoginNewAsync();
        _factory.SessionRepository.ResetCounters();

        const int concurrency = 32;
        var requests = Enumerable.Range(0, concurrency)
            .Select(_ => GetProfileAsync(session.AccessToken))
            .ToArray();

        var responses = await Task.WhenAll(requests);

        try
        {
            Assert.All(
                responses,
                response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
            Assert.Equal(
                concurrency,
                _factory.SessionRepository.FindAccessStateCalls);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task ApiReiniciadaTrasRevocacionSinRedis_AccessTokenSigueDenegado()
    {
        var accounts = new InMemoryAccountRepository();
        var sessions = new InMemoryRefreshSessionRepository();
        var email = AuthTestHelpers.UniqueEmail();
        await accounts.AddAsync(TestAccountFactory.Create(email));

        string accessToken;
        Guid sessionId;

        // Primera instancia: la revocación durable gana, pero la escritura en
        // Redis se pierde y el proceso desaparece antes de reintentarla.
        using (var firstInstance = new SharedStateApiFactory(accounts, sessions))
        using (var firstClient = firstInstance.CreateClient())
        {
            using var login = await AuthTestHelpers.LoginAsync(firstClient, email);
            var tokens = await AuthTestHelpers.ReadTokensAsync(login);
            accessToken = tokens.AccessToken;
            sessionId = AuthTestHelpers.GetSessionId(tokens.RefreshToken);

            firstInstance.SessionDenylist.FailWrites = true;

            using var logout = await LogoutAsync(firstClient, accessToken);
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        }

        // Segunda instancia (reinicio): denylist vacía, misma sesión durable.
        using var restarted = new SharedStateApiFactory(accounts, sessions);
        using var restartedClient = restarted.CreateClient();

        Assert.Equal(
            SessionDenialStatus.NotDenied,
            await restarted.SessionDenylist.CheckAsync(sessionId));
        restarted.SessionStore.ResetCounters();

        using var response = await GetProfileAsync(restartedClient, accessToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(restarted.SessionStore.FindAccessStateCalls >= 1);
    }

    [Fact]
    public async Task DosInstanciasConDenylistsDistintas_DenieganSesionRevocada()
    {
        var accounts = new InMemoryAccountRepository();
        var sessions = new InMemoryRefreshSessionRepository();
        var email = AuthTestHelpers.UniqueEmail();
        await accounts.AddAsync(TestAccountFactory.Create(email));

        using var firstInstance = new SharedStateApiFactory(accounts, sessions);
        using var firstClient = firstInstance.CreateClient();
        using var secondInstance = new SharedStateApiFactory(accounts, sessions);
        using var secondClient = secondInstance.CreateClient();

        using var login = await AuthTestHelpers.LoginAsync(firstClient, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        var sessionId = AuthTestHelpers.GetSessionId(tokens.RefreshToken);

        // La instancia A revoca en Mongo, pero su escritura Redis falla. La
        // instancia B nunca recibió la marca degradada.
        firstInstance.SessionDenylist.FailWrites = true;
        using var logout = await LogoutAsync(firstClient, tokens.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        Assert.Equal(
            SessionDenialStatus.NotDenied,
            await secondInstance.SessionDenylist.CheckAsync(sessionId));
        secondInstance.SessionStore.ResetCounters();

        using var response = await GetProfileAsync(secondClient, tokens.AccessToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(secondInstance.SessionStore.FindAccessStateCalls >= 1);
    }

    [Fact]
    public async Task SesionDeOtroUsuarioConFirmaValida_Deniega()
    {
        var owner = await AuthTestHelpers.SeedAccountAsync(
            _factory,
            AuthTestHelpers.UniqueEmail());
        var attacker = await AuthTestHelpers.SeedAccountAsync(
            _factory,
            AuthTestHelpers.UniqueEmail());

        var ownerSessionId = Guid.NewGuid();
        await _factory.Sessions.CreateAsync(
            CreateSession(ownerSessionId, owner.Id));

        // Firma, emisor y audiencia válidos, pero el sid pertenece a otra cuenta.
        var token = JwtTestTokenFactory.Create(attacker.Id, ownerSessionId);

        using var response = await GetProfileAsync(token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(_factory.SessionRepository.FindAccessStateCalls >= 1);
    }

    [Fact]
    public async Task SesionVencidaConAccessTokenVigente_Deniega()
    {
        var session = await LoginNewAsync();
        var sessionId = AuthTestHelpers.GetSessionId(session.RefreshToken);

        // El refresh ya venció; el JWT de acceso sigue dentro de su exp.
        _factory.Sessions.SetExpiresAt(
            sessionId,
            DateTimeOffset.UtcNow.AddMinutes(-1));

        using var response = await GetProfileAsync(session.AccessToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(_factory.SessionRepository.FindAccessStateCalls >= 1);
    }

    [Fact]
    public async Task RedisRecuperado_MantieneSesionActivaYNoReactivaRevocadas()
    {
        var session = await LoginNewAsync();
        _factory.SessionDenylist.Status = SessionDenialStatus.Unavailable;

        using var duringOutage = await GetProfileAsync(session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, duringOutage.StatusCode);

        var stored = await _factory.Sessions.FindByIdAsync(
            AuthTestHelpers.GetSessionId(session.RefreshToken));
        Assert.NotNull(stored);
        Assert.Null(stored.RevokedAt);

        _factory.SessionDenylist.Status = SessionDenialStatus.NotDenied;
        _factory.SessionRepository.ResetCounters();

        using var afterRecovery = await GetProfileAsync(session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, afterRecovery.StatusCode);
        Assert.Equal(1, _factory.SessionRepository.FindAccessStateCalls);
    }

    private async Task<TestSession> LoginNewAsync()
    {
        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(_factory, email);

        return await LoginExistingAsync(email);
    }

    private async Task<TestSession> LoginExistingAsync(string email)
    {
        using var login = await AuthTestHelpers.LoginAsync(_client, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);

        return new TestSession(email, tokens.AccessToken, tokens.RefreshToken);
    }

    private async Task RevokeSessionAsync(TestSession session)
    {
        var sessionId = AuthTestHelpers.GetSessionId(session.RefreshToken);
        var stored = await _factory.Sessions.FindByIdAsync(sessionId)
            ?? throw new InvalidOperationException("La sesión no existe.");
        await _factory.Sessions.RevokeAsync(
            sessionId,
            stored.AccountId,
            DateTimeOffset.UtcNow,
            "test");
    }

    private Task<HttpResponseMessage> GetProfileAsync(string accessToken) =>
        GetProfileAsync(_client, accessToken);

    private static Task<HttpResponseMessage> GetProfileAsync(
        HttpClient client,
        string accessToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/perfil/mi-perfil");
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
        return client.SendAsync(request);
    }

    private Task<HttpResponseMessage> LogoutAsync(string accessToken) =>
        LogoutAsync(_client, accessToken);

    private static Task<HttpResponseMessage> LogoutAsync(
        HttpClient client,
        string accessToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout");
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
        return client.SendAsync(request);
    }

    private static RefreshSession CreateSession(Guid sessionId, Guid accountId)
    {
        var now = DateTimeOffset.UtcNow;

        return new RefreshSession(
            sessionId,
            accountId,
            $"hash:{sessionId:N}",
            now,
            now.AddDays(30),
            [],
            RevokedAt: null,
            RevokedReason: null,
            now,
            now);
    }

    private Task<HttpResponseMessage> RefreshAsync(string refreshToken) =>
        _client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new { refreshToken });

    private Task<HttpResponseMessage> RequestPasswordResetAsync(string email) =>
        _client.PostAsJsonAsync(
            "/api/v1/auth/recuperacion/solicitud",
            new { correo = email });

    private sealed record TestSession(string Email, string AccessToken, string RefreshToken);
}
