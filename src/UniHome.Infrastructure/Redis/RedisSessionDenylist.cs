using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UniHome.Application.Identity.Abstractions;

namespace UniHome.Infrastructure.Redis;

/// <summary>
/// Denylist de <c>sid</c> respaldada por Upstash Redis (API REST).
/// <para>
/// Es un mecanismo complementario: un <see cref="SessionDenialStatus.Blocked"/>
/// permite denegar sin consultar MongoDB, pero
/// <see cref="SessionDenialStatus.NotDenied"/> y
/// <see cref="SessionDenialStatus.Unavailable"/> obligan al middleware JWT a
/// validar la sesión durable en MongoDB. La ausencia de una clave nunca se
/// interpreta como sesión válida.
/// </para>
/// <para>
/// La escritura es best-effort: el estado durable ya quedó en MongoDB antes de
/// llamar a este adaptador. Un fallo de SET solo se registra; Mongo sigue
/// bloqueando el token en cada petición.
/// </para>
/// </summary>
public sealed class RedisSessionDenylist : ISessionDenylist, IDisposable
{
    private const string KeyPrefix = "denylist:sid:";

    private readonly UpstashRedisClient _client;
    private readonly ILogger<RedisSessionDenylist> _logger;

    public RedisSessionDenylist(
        IOptions<RedisOptions> options,
        ILogger<RedisSessionDenylist> logger,
        HttpClient? httpClient = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _client = new UpstashRedisClient(options, logger, httpClient);
    }

    public async Task DenyAsync(
        Guid sessionId,
        TimeSpan ttl,
        CancellationToken cancellationToken = default)
    {
        if (sessionId == Guid.Empty)
        {
            return;
        }

        try
        {
            var succeeded = await _client
                .SetAsync(
                    BuildKey(sessionId),
                    "1",
                    ttl,
                    cancellationToken,
                    maxAttemptsOverride: 1)
                .ConfigureAwait(false);

            if (!succeeded)
            {
                _logger.LogWarning(
                    "No se pudo escribir la denylist del sid {SessionId} en Redis; " +
                    "MongoDB sigue siendo la fuente autoritativa de revocación.",
                    sessionId);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                "Excepción al escribir la denylist del sid {SessionId} en Redis. " +
                "Tipo={ExceptionType}; MongoDB sigue siendo la fuente autoritativa.",
                sessionId,
                exception.GetType().FullName);
        }
    }

    public async Task<SessionDenialStatus> CheckAsync(
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        if (sessionId == Guid.Empty)
        {
            return SessionDenialStatus.NotDenied;
        }

        try
        {
            var exists = await _client
                .ExistsAsync(
                    BuildKey(sessionId),
                    cancellationToken,
                    maxAttemptsOverride: 1)
                .ConfigureAwait(false);

            return exists switch
            {
                true => SessionDenialStatus.Blocked,
                false => SessionDenialStatus.NotDenied,
                null => SessionDenialStatus.Unavailable
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                "Excepción al consultar la denylist del sid {SessionId} en Redis. " +
                "Tipo={ExceptionType}; se validará la sesión en MongoDB.",
                sessionId,
                exception.GetType().FullName);

            return SessionDenialStatus.Unavailable;
        }
    }

    private static string BuildKey(Guid sessionId) => KeyPrefix + sessionId.ToString("N");

    public void Dispose() => _client.Dispose();
}
