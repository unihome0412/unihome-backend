using UniHome.Application.Abstractions.Caching;
using UniHome.Application.AdminAudit;
using UniHome.Application.Common;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Identity.Exceptions;
using UniHome.Application.OccupancyLinks.Abstractions;
using UniHome.Application.Units.Abstractions;
using UniHome.Application.Visits.Abstractions;
using UniHome.Domain.AdminAudit;
using UniHome.Domain.Accounts;

namespace UniHome.Application.Identity.Admin;

/// <summary>
/// EP-M13-01 (HU-072): el administrador suspende o reactiva la cuenta de un
/// usuario. Suspender revoca todas sus sesiones activas, igual que la
/// eliminación de cuenta (HU-096): una cuenta suspendida no debe seguir
/// operando con un token ya emitido.
/// Bloque 4: suspender también vence de inmediato las invitaciones vigentes
/// de las unidades del propietario (ya no se puede unir nadie nuevo con un
/// código existente) y saca sus unidades/propiedades del contenido público
/// (exploración, mapa, tarjeta y ficha), invalidando el output cache por tag
/// para que el efecto sea inmediato y no espere el TTL. Los inquilinos ya
/// activos no se expulsan: es una decisión deliberada, no un olvido (ver
/// Memoria.md).
/// M15: suspender cancela también sus visitas activas, como estudiante y como
/// arrendador, para liberar los turnos.
/// </summary>
public sealed class SetAccountStatusService
{
    private const string SuspensionReason = "account_suspended_by_admin";
    private const string ReactivationCleanupReason = "account_reactivation_cleanup";

    /// <summary>Motivo visible en las visitas canceladas en cascada; no revela la causa.</summary>
    public const string VisitCancellationReason = "Cuenta no disponible";

    private readonly IAccountRepository _accounts;
    private readonly IRefreshSessionRepository _sessions;
    private readonly ISessionDenylist _denylist;
    private readonly IAuthTokenSettings _tokenSettings;
    private readonly IUnitRepository _units;
    private readonly IUnitInvitationRepository _invitations;
    private readonly IPublicCacheInvalidator _publicCache;
    private readonly AdminAuditRecorder _audit;
    private readonly ISystemClock _clock;
    private readonly IVisitRequestRepository _visits;

    public SetAccountStatusService(
        IAccountRepository accounts,
        IRefreshSessionRepository sessions,
        ISessionDenylist denylist,
        IAuthTokenSettings tokenSettings,
        IUnitRepository units,
        IUnitInvitationRepository invitations,
        IPublicCacheInvalidator publicCache,
        AdminAuditRecorder audit,
        ISystemClock clock,
        IVisitRequestRepository visits)
    {
        _accounts = accounts;
        _sessions = sessions;
        _denylist = denylist;
        _tokenSettings = tokenSettings;
        _units = units;
        _invitations = invitations;
        _publicCache = publicCache;
        _audit = audit;
        _clock = clock;
        _visits = visits;
    }

    public async Task<OperationResult<Account>> SetStatusAsync(
        Guid callerAccountId,
        Guid targetAccountId,
        bool suspender,
        CancellationToken cancellationToken = default)
    {
        if (callerAccountId == targetAccountId)
        {
            return OperationResult<Account>.Forbidden();
        }

        var account = await _accounts.FindByIdAsync(targetAccountId, cancellationToken).ConfigureAwait(false);

        if (account is null)
        {
            return OperationResult<Account>.NotFound();
        }

        try
        {
            if (suspender)
            {
                account.Suspend();
            }
            else
            {
                account.Reactivate();
            }
        }
        catch (InvalidOperationException exception)
        {
            return OperationResult<Account>.ValidationFailed("estado", exception.Message);
        }

        if (!suspender)
        {
            // Una suspensión anterior pudo quedar sin revocación por un fallo de
            // almacenamiento. Se limpian esas sesiones residuales antes de volver
            // a Active para que no recuperen acceso al reactivar la cuenta.
            var residualSessionIds = await _sessions
                .RevokeAllForAccountAsync(
                    account.Id,
                    _clock.UtcNow,
                    ReactivationCleanupReason,
                    cancellationToken)
                .ConfigureAwait(false);

            await DenySessionsAsync(residualSessionIds, cancellationToken).ConfigureAwait(false);

            // La cuenta sigue Suspended hasta que la revocación termine; si falla,
            // el estado no se modifica y la operación puede reintentarse.
            try
            {
                await _accounts.UpdateAsync(account, cancellationToken).ConfigureAwait(false);
            }
            catch (AccountConcurrencyException)
            {
                return OperationResult<Account>.Conflict();
            }

            // Las propiedades vuelven a aparecer en el contenido público de
            // inmediato; las invitaciones ya vencidas no se reviven.
            await _publicCache
                .EvictAsync(PublicCacheTags.Exploration, CancellationToken.None)
                .ConfigureAwait(false);

            await _audit
                .RecordAsync(callerAccountId, AdminAuditAction.CuentaReactivada, account.Id, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            return OperationResult<Account>.Success(account);
        }

        // En suspensión se actualiza primero el estado: cualquier login concurrente
        // ya encontrará la cuenta bloqueada. Las sesiones existentes se revocan
        // después; si esa escritura falla, la reactivación limpia lo residual.
        try
        {
            await _accounts.UpdateAsync(account, cancellationToken).ConfigureAwait(false);
        }
        catch (AccountConcurrencyException)
        {
            return OperationResult<Account>.Conflict();
        }

        var revokedSessionIds = await _sessions
            .RevokeAllForAccountAsync(account.Id, _clock.UtcNow, SuspensionReason, cancellationToken)
            .ConfigureAwait(false);

        await DenySessionsAsync(revokedSessionIds, cancellationToken).ConfigureAwait(false);
        await ExpireOwnedInvitationsAsync(account.Id, cancellationToken).ConfigureAwait(false);
        await _visits
            .CancelActiveForAccountAsync(account.Id, VisitCancellationReason, _clock.UtcNow, cancellationToken)
            .ConfigureAwait(false);

        // Saca de inmediato las unidades/propiedades del propietario del
        // contenido público (exploración, mapa, tarjeta, ficha); no espera el
        // TTL del output cache.
        await _publicCache
            .EvictAsync(PublicCacheTags.Exploration, CancellationToken.None)
            .ConfigureAwait(false);

        await _audit
            .RecordAsync(callerAccountId, AdminAuditAction.CuentaSuspendida, account.Id, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return OperationResult<Account>.Success(account);
    }

    private async Task ExpireOwnedInvitationsAsync(Guid ownerAccountId, CancellationToken cancellationToken)
    {
        var ownedUnits = await _units.ListByOwnerAsync(ownerAccountId, cancellationToken).ConfigureAwait(false);

        if (ownedUnits.Count == 0)
        {
            return;
        }

        await _invitations
            .ExpireActiveByUnitIdsAsync(
                ownedUnits.Select(unit => unit.Id).ToArray(),
                _clock.UtcNow,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private Task DenySessionsAsync(
        IReadOnlyList<Guid> sessionIds,
        CancellationToken cancellationToken) =>
        Task.WhenAll(sessionIds.Select(sessionId =>
            _denylist.DenyAsync(sessionId, _tokenSettings.AccessTokenLifetime, cancellationToken)));
}
