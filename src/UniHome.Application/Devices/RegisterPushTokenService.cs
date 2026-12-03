using UniHome.Application.Abstractions.RateLimiting;
using UniHome.Application.Common;
using UniHome.Application.Devices.Abstractions;
using UniHome.Application.Identity.Abstractions;
using UniHome.Domain.Devices;

namespace UniHome.Application.Devices;

/// <summary>
/// EP-M14-01: registra (upsert) el <c>ExpoPushToken</c> del teléfono para la
/// cuenta del JWT. Reasigna el token si estaba ligado a otra cuenta y conserva
/// como máximo <see cref="MaxTokensPerAccount"/> por cuenta.
/// </summary>
public sealed class RegisterPushTokenService
{
    public const int MaxTokensPerAccount = 10;
    public const int RegistrationsPerWindow = 20;
    public const int WindowSeconds = 60;
    private const string RateLimitKeyPrefix = "unihome:rl:push-token-register:";

    private readonly IDevicePushTokenRepository _tokens;
    private readonly IDistributedRateLimiter _rateLimiter;
    private readonly ISystemClock _clock;

    public RegisterPushTokenService(
        IDevicePushTokenRepository tokens,
        IDistributedRateLimiter rateLimiter,
        ISystemClock clock)
    {
        _tokens = tokens;
        _rateLimiter = rateLimiter;
        _clock = clock;
    }

    public async Task<OperationResult<bool>> RegisterAsync(
        Guid accountId,
        string? token,
        string? plataforma,
        CancellationToken cancellationToken = default)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var trimmedToken = token?.Trim();

        if (!DevicePushToken.IsValidToken(trimmedToken))
        {
            errors["token"] = ["El token push es obligatorio y debe tener el formato ExponentPushToken[...]."];
        }

        if (!DevicePushToken.TryParsePlatform(plataforma, out var platform))
        {
            errors["plataforma"] = ["La plataforma debe ser \"android\" o \"ios\"."];
        }

        if (errors.Count > 0)
        {
            return OperationResult<bool>.ValidationFailed(errors);
        }

        // Fail-open igual que el chat: el límite evita abuso, no protege una
        // invariante de negocio.
        var rateLimit = await _rateLimiter
            .CheckAndIncrementAsync(
                RateLimitKeyPrefix + accountId.ToString("N"),
                RegistrationsPerWindow,
                TimeSpan.FromSeconds(WindowSeconds),
                cancellationToken)
            .ConfigureAwait(false);

        if (!rateLimit.IsAllowed && !rateLimit.IsServiceUnavailable)
        {
            return OperationResult<bool>.RateLimited();
        }

        var pushToken = DevicePushToken.Create(trimmedToken!, accountId, platform, _clock.UtcNow);
        await _tokens.UpsertAsync(pushToken, cancellationToken).ConfigureAwait(false);

        var owned = await _tokens.ListByAccountAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (owned.Count > MaxTokensPerAccount)
        {
            var stale = owned
                .OrderByDescending(item => item.UpdatedAt)
                .Skip(MaxTokensPerAccount)
                .Select(item => item.Token)
                .ToArray();
            await _tokens.RemoveTokensAsync(stale, cancellationToken).ConfigureAwait(false);
        }

        return OperationResult<bool>.Success(true);
    }
}
