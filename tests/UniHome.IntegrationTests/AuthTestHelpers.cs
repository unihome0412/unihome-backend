using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using UniHome.Api.Contracts.Auth;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Identity.Sessions;
using UniHome.Domain.Accounts;
using UniHome.IntegrationTests.TestSupport;

namespace UniHome.IntegrationTests;

internal static class AuthTestHelpers
{
    public const string Password = "ClaveSegura1";

    private static readonly JsonSerializerOptions SerializerOptions =
        new(JsonSerializerDefaults.Web);

    public static string UniqueEmail() => $"ana.{Guid.NewGuid():N}@uni.edu";

    public static async Task<Account> SeedAccountAsync(
        UniHomeApiFactory factory,
        string email,
        AccountStatus status = AccountStatus.Active,
        bool emailConfirmed = true,
        Guid? id = null,
        DateOnly? birthDate = null)
    {
        var account = TestSupport.TestAccountFactory.Create(
            email,
            Password,
            status,
            emailConfirmed,
            id,
            birthDate);

        await factory.Accounts.AddAsync(account);
        return account;
    }

    public static async Task<Account> SeedUnconfirmedAccountWithVerificationAsync(
        UniHomeApiFactory factory,
        string email)
    {
        var account = TestSupport.TestAccountFactory.Create(
            email,
            Password,
            AccountStatus.Active,
            emailConfirmed: false);

        account.IssueEmailVerification(
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"protected:{email}")),
            DateTimeOffset.UtcNow);

        await factory.Accounts.AddAsync(account);
        return account;
    }

    public static Task<HttpResponseMessage> LoginAsync(
        HttpClient client,
        string email,
        string password = Password) =>
        client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new { correo = email, contrasena = password });

    public static async Task<LoginResponse> ReadTokensAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();

        return JsonSerializer.Deserialize<LoginResponse>(json, SerializerOptions)
            ?? throw new InvalidOperationException("La respuesta no contiene tokens.");
    }

    public static Guid GetSessionId(string refreshToken)
    {
        var separator = refreshToken.IndexOf('.', StringComparison.Ordinal);

        if (separator <= 0)
        {
            throw new InvalidOperationException("El refresh token no contiene la sesión.");
        }

        return Guid.ParseExact(refreshToken[..separator], "N");
    }

    public static string InvalidPasswordResetToken() =>
        $"{Guid.NewGuid():N}.{new string('B', 43)}";

    /// <summary>
    /// Crea una sesión real en el repositorio en memoria y firma un JWT con su
    /// sid. Necesario desde que MongoDB es autoritativo para validar sesiones.
    /// </summary>
    public static string CreateSessionToken(
        UniHomeApiFactory factory,
        Guid accountId,
        bool includeAdminClaim = false,
        DateTimeOffset? expiresAt = null,
        DateTimeOffset? notBefore = null)
    {
        var sessionId = Guid.NewGuid();
        factory.Sessions.CreateAsync(CreateSession(sessionId, accountId))
            .GetAwaiter()
            .GetResult();

        return JwtTestTokenFactory.Create(
            accountId,
            sessionId,
            expiresAt: expiresAt,
            notBefore: notBefore,
            includeAdminClaim: includeAdminClaim);
    }

    /// <summary>Igual que la sobrecarga anterior, pero contra un repositorio real.</summary>
    public static async Task<string> CreateSessionTokenAsync(
        IRefreshSessionRepository sessions,
        Guid accountId,
        bool includeAdminClaim = false,
        DateTimeOffset? expiresAt = null,
        DateTimeOffset? notBefore = null)
    {
        var sessionId = Guid.NewGuid();
        await sessions.CreateAsync(CreateSession(sessionId, accountId));

        return JwtTestTokenFactory.Create(
            accountId,
            sessionId,
            expiresAt: expiresAt,
            notBefore: notBefore,
            includeAdminClaim: includeAdminClaim);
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
}
