using UniHome.Application.Identity.Abstractions;
using UniHome.Domain.Accounts;

namespace UniHome.Application.Identity.Sessions;

/// <summary>
/// Decide si un access token ya validado criptográficamente puede continuar.
/// MongoDB es la fuente autoritativa de la sesión: Redis solo permite denegar
/// antes, si ya contiene el bloqueo. La ausencia de una clave en Redis no se
/// interpreta como sesión válida, de modo que una pérdida completa de Redis o
/// un reinicio del proceso no reactivan tokens revocados.
/// </summary>
public sealed class SessionAccessValidator
{
    private readonly ISessionDenylist _denylist;
    private readonly IRefreshSessionRepository _sessions;
    private readonly IAccountRepository _accounts;
    private readonly ISystemClock _clock;

    public SessionAccessValidator(
        ISessionDenylist denylist,
        IRefreshSessionRepository sessions,
        IAccountRepository accounts,
        ISystemClock clock)
    {
        _denylist = denylist;
        _sessions = sessions;
        _accounts = accounts;
        _clock = clock;
    }

    /// <summary>
    /// Redis se consulta primero porque un <c>Blocked</c> permite cortar sin
    /// viaje a MongoDB. Para <c>NotDenied</c> o <c>Unavailable</c>, la decisión
    /// de sesión se toma siempre contra MongoDB. Ambas lecturas durables son
    /// proyecciones mínimas por clave primaria, no cargan el historial de tokens
    /// ni el hash de contraseña. Una falla de MongoDB se propaga como
    /// <c>StorageUnavailableException</c> y termina en 503.
    /// </summary>
    public async Task<SessionAccessStatus> ValidateAsync(
        Guid accountId,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        var denial = await _denylist
            .CheckAsync(sessionId, cancellationToken)
            .ConfigureAwait(false);

        if (denial == SessionDenialStatus.Blocked)
        {
            return SessionAccessStatus.Denied;
        }

        // Redis NotDenied no es prueba de que la sesión siga vigente: sus
        // claves pueden haberse perdido o la revocación pudo fallar antes de
        // escribirlas. MongoDB es la fuente autoritativa.
        var session = await _sessions
            .FindAccessStateAsync(sessionId, cancellationToken)
            .ConfigureAwait(false);

        if (session is null ||
            session.AccountId != accountId ||
            session.RevokedAt is not null ||
            session.ExpiresAt <= _clock.UtcNow)
        {
            return SessionAccessStatus.Denied;
        }

        var account = await _accounts
            .FindAccessStateAsync(accountId, cancellationToken)
            .ConfigureAwait(false);

        if (account is null ||
            account.Status != AccountStatus.Active ||
            !account.IsEmailConfirmed)
        {
            return SessionAccessStatus.Denied;
        }

        return SessionAccessStatus.Allowed;
    }
}

public enum SessionAccessStatus
{
    Allowed,
    Denied
}
