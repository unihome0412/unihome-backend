using UniHome.Application.Abstractions.Caching;
using UniHome.Application.AdminAudit;
using UniHome.Application.Devices.Abstractions;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Identity.Exceptions;
using UniHome.Application.OccupancyLinks;
using UniHome.Application.OccupancyLinks.Abstractions;
using UniHome.Application.Units.Abstractions;
using UniHome.Application.Visits.Abstractions;
using UniHome.Domain.AdminAudit;
using UniHome.Domain.Accounts;
using UniHome.Domain.OccupancyLinks;

namespace UniHome.Application.Identity.DeleteAccount;

/// <summary>
/// EP-M01-09 (HU-096). Exige Bearer, contraseña y
/// <c>confirmacionPerdidaInformacion = true</c>; borrado lógico
/// (<see cref="AccountStatus.Deleted"/>) con anonimización de correo y nombre
/// visible para liberar el correo y permitir un nuevo registro con las mismas
/// credenciales, y revocación de todas las sesiones en todos los dispositivos.
/// Al eliminarse, desvincula en cascada cualquier vínculo de ocupación activo
/// (tanto como inquilino como de inquilinos en unidades propias), libera cupos,
/// recalcula la disponibilidad de las unidades afectadas, vence invitaciones
/// vigentes, borra sus tokens de notificaciones push y saca sus propiedades
/// del contenido público para que las cuentas previamente enlazadas nunca
/// queden bloqueadas ni reciban nulos o errores.
/// M15: cancela también sus visitas activas, como estudiante y como arrendador.
/// Un administrador (ARQ-004) no puede eliminar su propia cuenta por esta vía.
/// </summary>
public sealed class DeleteAccountService
{
    private const string DeletionReason = "account_deleted";

    private readonly IAccountRepository _accounts;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IRefreshSessionRepository _sessions;
    private readonly ISessionDenylist _denylist;
    private readonly IAuthTokenSettings _tokenSettings;
    private readonly IOccupancyLinkRepository _occupancyLinks;
    private readonly IUnitRepository _units;
    private readonly UnitAvailabilityRecalculator _availabilityRecalculator;
    private readonly IUnitInvitationRepository _invitations;
    private readonly IPublicCacheInvalidator _publicCache;
    private readonly AdminAuditRecorder _audit;
    private readonly IAdminAccessChecker _adminAccess;
    private readonly ISystemClock _clock;
    private readonly IDevicePushTokenRepository _pushTokens;
    private readonly IVisitRequestRepository _visits;

    public DeleteAccountService(
        IAccountRepository accounts,
        IPasswordHasher passwordHasher,
        IRefreshSessionRepository sessions,
        ISessionDenylist denylist,
        IAuthTokenSettings tokenSettings,
        IOccupancyLinkRepository occupancyLinks,
        IUnitRepository units,
        UnitAvailabilityRecalculator availabilityRecalculator,
        IUnitInvitationRepository invitations,
        IPublicCacheInvalidator publicCache,
        AdminAuditRecorder audit,
        IAdminAccessChecker adminAccess,
        ISystemClock clock,
        IDevicePushTokenRepository pushTokens,
        IVisitRequestRepository visits)
    {
        _accounts = accounts;
        _passwordHasher = passwordHasher;
        _sessions = sessions;
        _denylist = denylist;
        _tokenSettings = tokenSettings;
        _occupancyLinks = occupancyLinks;
        _units = units;
        _availabilityRecalculator = availabilityRecalculator;
        _invitations = invitations;
        _publicCache = publicCache;
        _audit = audit;
        _adminAccess = adminAccess;
        _clock = clock;
        _pushTokens = pushTokens;
        _visits = visits;
    }

    public async Task<DeleteAccountResult> DeleteAsync(
        DeleteAccountCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.AccountId == Guid.Empty)
        {
            return DeleteAccountResult.AccountNotFound();
        }

        if (!command.ConfirmedDataLoss)
        {
            return DeleteAccountResult.ConfirmationMissing();
        }

        var account = await _accounts
            .FindByIdAsync(command.AccountId, cancellationToken)
            .ConfigureAwait(false);

        if (account is null || account.Status == AccountStatus.Deleted)
        {
            return DeleteAccountResult.AccountNotFound();
        }

        if (string.IsNullOrEmpty(command.Password) ||
            !_passwordHasher.VerifyPassword(account.PasswordHash, command.Password))
        {
            return DeleteAccountResult.IncorrectPassword();
        }

        if (_adminAccess.IsAdmin(account.Id))
        {
            return DeleteAccountResult.AdminCannotSelfDelete();
        }

        var now = _clock.UtcNow;
        account.Delete(now);

        try
        {
            await _accounts.UpdateAsync(account, cancellationToken).ConfigureAwait(false);
        }
        catch (AccountConcurrencyException)
        {
            return DeleteAccountResult.Conflict();
        }

        var revokeSessionsTask = _sessions.RevokeAllForAccountAsync(
            account.Id, now, DeletionReason, cancellationToken);
        var endTenantLinksTask = EndActiveTenantLinksAsync(account.Id, now, cancellationToken);
        var ownedUnitsTask = _units.ListByOwnerAsync(account.Id, cancellationToken);
        var auditTask = _audit.RecordAsync(
            account.Id, AdminAuditAction.CuentaEliminada, account.Id, cancellationToken: cancellationToken);
        // M14: el teléfono deja de recibir notificaciones push de la cuenta eliminada.
        var pushTokensTask = _pushTokens.RemoveAllForAccountAsync(account.Id, cancellationToken);
        // M15: libera los turnos de sus visitas activas (como estudiante y como arrendador).
        var visitsTask = _visits.CancelActiveForAccountAsync(
            account.Id,
            Admin.SetAccountStatusService.VisitCancellationReason,
            now,
            cancellationToken);

        await Task.WhenAll(revokeSessionsTask, endTenantLinksTask, ownedUnitsTask, auditTask, pushTokensTask, visitsTask)
            .ConfigureAwait(false);

        var revokedSessionIds = await revokeSessionsTask.ConfigureAwait(false);
        var ownedUnits = await ownedUnitsTask.ConfigureAwait(false);

        var followUpTasks = new List<Task>
        {
            DenylistSessionsAsync(revokedSessionIds, cancellationToken)
        };

        if (ownedUnits.Count > 0)
        {
            followUpTasks.Add(EndActiveLinksOnOwnedUnitsAsync(ownedUnits, now, cancellationToken));
            followUpTasks.Add(_invitations.ExpireActiveByUnitIdsAsync(
                ownedUnits.Select(unit => unit.Id).ToArray(),
                now,
                cancellationToken));
            followUpTasks.Add(_publicCache.EvictAsync(
                PublicCacheTags.Exploration,
                CancellationToken.None));
        }

        await Task.WhenAll(followUpTasks).ConfigureAwait(false);

        return DeleteAccountResult.Deleted();
    }

    private async Task EndActiveTenantLinksAsync(
        Guid tenantAccountId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var tenantLinks = await _occupancyLinks
            .ListActiveByTenantAsync(tenantAccountId, cancellationToken)
            .ConfigureAwait(false);

        foreach (var link in tenantLinks)
        {
            var ended = await _occupancyLinks
                .TryEndActiveAsync(
                    tenantAccountId,
                    link.UnitId,
                    OccupancyEndReason.AbandonoInquilino,
                    now,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!ended)
            {
                continue;
            }

            var unit = await _units
                .FindByIdAsync(link.UnitId, cancellationToken)
                .ConfigureAwait(false);

            if (unit is null)
            {
                continue;
            }

            var remaining = await _units
                .ReleaseSlotAsync(unit.Id, unit.PropertyId, cancellationToken)
                .ConfigureAwait(false);
            await _availabilityRecalculator
                .RecomputeAsync(unit, remaining, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task EndActiveLinksOnOwnedUnitsAsync(
        IReadOnlyList<Domain.Units.Unit> ownedUnits,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        foreach (var unit in ownedUnits)
        {
            var activeTenants = await _occupancyLinks
                .ListActiveByUnitAsync(unit.Id, cancellationToken)
                .ConfigureAwait(false);

            foreach (var tenantLink in activeTenants)
            {
                var ended = await _occupancyLinks
                    .TryEndActiveAsync(
                        tenantLink.TenantAccountId,
                        unit.Id,
                        OccupancyEndReason.BajaPorPropietario,
                        now,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!ended)
                {
                    continue;
                }

                var remaining = await _units
                    .ReleaseSlotAsync(unit.Id, unit.PropertyId, cancellationToken)
                    .ConfigureAwait(false);
                await _availabilityRecalculator
                    .RecomputeAsync(unit, remaining, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private Task DenylistSessionsAsync(
        IReadOnlyList<Guid> sessionIds,
        CancellationToken cancellationToken) =>
        Task.WhenAll(sessionIds.Select(sessionId =>
            _denylist.DenyAsync(sessionId, _tokenSettings.AccessTokenLifetime, cancellationToken)));
}
