using UniHome.Domain.Visits;
using UniHome.Application.AdminAudit;
using UniHome.Application.Common;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Identity.Admin;
using UniHome.Application.Identity.Exceptions;
using UniHome.Domain.AdminAudit;
using UniHome.Domain.Accounts;
using UniHome.Infrastructure.Redis;
using UniHome.UnitTests.TestSupport;

namespace UniHome.UnitTests.Application;

public sealed class SetAccountStatusServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 10, 0, 0, TimeSpan.Zero);

    private static SetAccountStatusService CreateService(
        IAccountRepository accounts,
        FakeRefreshSessionRepository? sessions = null,
        InMemorySessionDenylist? denylist = null,
        FakeUnitRepository? units = null,
        FakeUnitInvitationRepository? invitations = null,
        FakePublicCacheInvalidator? publicCache = null,
        FakeAdminAuditRepository? auditRepository = null,
        InMemoryVisitRequestRepository? visits = null) =>
        new(
            accounts,
            sessions ?? new FakeRefreshSessionRepository(),
            denylist ?? new InMemorySessionDenylist(),
            new FixedAuthTokenSettings(),
            units ?? new FakeUnitRepository(),
            invitations ?? new FakeUnitInvitationRepository(),
            publicCache ?? new FakePublicCacheInvalidator(),
            new AdminAuditRecorder(auditRepository ?? new FakeAdminAuditRepository(), new FixedClock(Now)),
            new FixedClock(Now),
            visits ?? new InMemoryVisitRequestRepository());

    [Fact]
    public async Task SetStatusAsync_Suspender_CambiaEstadoYRevocaTodasLasSesiones()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        await accounts.AddAsync(account);
        var sessions = new FakeRefreshSessionRepository();
        var session = CreateSession(account.Id);
        await sessions.CreateAsync(session);
        var denylist = new InMemorySessionDenylist();
        var service = CreateService(accounts, sessions, denylist);

        var result = await service.SetStatusAsync(Guid.NewGuid(), account.Id, suspender: true);

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(AccountStatus.Suspended, result.Value!.Status);
        Assert.NotNull((await sessions.FindByIdAsync(session.Id))!.RevokedAt);
        Assert.Equal(
            SessionDenialStatus.Blocked,
            await denylist.CheckAsync(session.Id));
    }

    [Fact]
    public async Task SetStatusAsync_Suspender_VenceLasInvitacionesVigentesYEvictaElCachePublico()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("duena@uni.edu");
        await accounts.AddAsync(account);
        var unit = ExplorationTestData.CreateUnit(account.Id, Guid.NewGuid(), 1000);
        var units = new FakeUnitRepository();
        units.Items.Add(unit);
        var invitations = new FakeUnitInvitationRepository();
        var invitation = UniHome.Domain.OccupancyLinks.UnitInvitation.Create(unit.Id, "ABCD1234", Now);
        await invitations.AddAsync(invitation);
        var publicCache = new FakePublicCacheInvalidator();
        var service = CreateService(accounts, units: units, invitations: invitations, publicCache: publicCache);

        var result = await service.SetStatusAsync(Guid.NewGuid(), account.Id, suspender: true);

        Assert.Equal(OperationStatus.Success, result.Status);
        var stored = await invitations.FindByCodeAsync("ABCD1234");
        Assert.True(stored!.IsExpired(Now));
        Assert.Contains(
            UniHome.Application.Abstractions.Caching.PublicCacheTags.Exploration,
            publicCache.EvictedTags);
    }

    [Fact]
    public async Task SetStatusAsync_Suspender_RegistraLaBitacoraSinDetalle()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana2@uni.edu");
        await accounts.AddAsync(account);
        var auditRepository = new FakeAdminAuditRepository();
        var caller = Guid.NewGuid();
        var service = CreateService(accounts, auditRepository: auditRepository);

        var result = await service.SetStatusAsync(caller, account.Id, suspender: true);

        Assert.Equal(OperationStatus.Success, result.Status);
        var entry = Assert.Single(auditRepository.Items);
        Assert.Equal(caller, entry.ActorAccountId);
        Assert.Equal(AdminAuditAction.CuentaSuspendida, entry.Action);
        Assert.Equal(account.Id, entry.TargetAccountId);
        Assert.Null(entry.Detail);
    }

    [Fact]
    public async Task SetStatusAsync_Reactivar_RegistraLaBitacora()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("suspendida3@uni.edu", status: AccountStatus.Suspended);
        await accounts.AddAsync(account);
        var auditRepository = new FakeAdminAuditRepository();
        var caller = Guid.NewGuid();
        var service = CreateService(accounts, auditRepository: auditRepository);

        var result = await service.SetStatusAsync(caller, account.Id, suspender: false);

        Assert.Equal(OperationStatus.Success, result.Status);
        var entry = Assert.Single(auditRepository.Items);
        Assert.Equal(AdminAuditAction.CuentaReactivada, entry.Action);
    }

    [Fact]
    public async Task ActualizacionObsoleta_TrasSuspension_NoResucitaLaCuenta()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("obsoleta@uni.edu");
        await accounts.AddAsync(account);
        var stale = AccountTestData.WithStatus(account, AccountStatus.Active);
        var service = CreateService(accounts);

        var suspended = await service.SetStatusAsync(Guid.NewGuid(), account.Id, suspender: true);

        Assert.Equal(OperationStatus.Success, suspended.Status);
        Assert.Equal(AccountStatus.Suspended, (await accounts.FindByIdAsync(account.Id))!.Status);

        await Assert.ThrowsAsync<AccountConcurrencyException>(
            () => accounts.UpdateAsync(stale));

        Assert.Equal(AccountStatus.Suspended, (await accounts.FindByIdAsync(account.Id))!.Status);
    }

    [Fact]
    public async Task SetStatusAsync_SuspenderConConflictoCAS_NoEjecutaEfectosSecundarios()
    {
        var inner = new InMemoryAccountRepository();
        var account = AccountTestData.Create("cas.suspender@uni.edu");
        await inner.AddAsync(account);
        var accounts = new ConflictOnUpdateAccountRepository(inner);

        var sessions = new FakeRefreshSessionRepository();
        var session = CreateSession(account.Id);
        await sessions.CreateAsync(session);
        var denylist = new InMemorySessionDenylist();

        var unit = ExplorationTestData.CreateUnit(account.Id, Guid.NewGuid(), 1000);
        var units = new FakeUnitRepository();
        units.Items.Add(unit);
        var invitations = new FakeUnitInvitationRepository();
        await invitations.AddAsync(
            UniHome.Domain.OccupancyLinks.UnitInvitation.Create(unit.Id, "CAS12345", Now));
        var publicCache = new FakePublicCacheInvalidator();
        var auditRepository = new FakeAdminAuditRepository();
        var service = CreateService(
            accounts,
            sessions,
            denylist,
            units,
            invitations,
            publicCache,
            auditRepository);

        accounts.FailNextUpdate();

        var result = await service.SetStatusAsync(Guid.NewGuid(), account.Id, suspender: true);

        Assert.Equal(OperationStatus.Conflict, result.Status);
        Assert.Null((await sessions.FindByIdAsync(session.Id))!.RevokedAt);
        Assert.Equal(SessionDenialStatus.NotDenied, await denylist.CheckAsync(session.Id));
        Assert.False((await invitations.FindByCodeAsync("CAS12345"))!.IsExpired(Now));
        Assert.Empty(publicCache.EvictedTags);
        Assert.Empty(auditRepository.Items);
    }

    [Fact]
    public async Task SetStatusAsync_ReactivarConConflictoCAS_RevocaResidualesPeroNoEvictaNiAudita()
    {
        var inner = new InMemoryAccountRepository();
        var account = AccountTestData.Create(
            "cas.reactivar@uni.edu",
            status: AccountStatus.Suspended);
        await inner.AddAsync(account);
        var accounts = new ConflictOnUpdateAccountRepository(inner);

        var sessions = new FakeRefreshSessionRepository();
        var residualSession = CreateSession(account.Id);
        await sessions.CreateAsync(residualSession);
        var denylist = new InMemorySessionDenylist();
        var publicCache = new FakePublicCacheInvalidator();
        var auditRepository = new FakeAdminAuditRepository();
        var service = CreateService(
            accounts,
            sessions,
            denylist,
            publicCache: publicCache,
            auditRepository: auditRepository);

        accounts.FailNextUpdate();

        var result = await service.SetStatusAsync(Guid.NewGuid(), account.Id, suspender: false);

        Assert.Equal(OperationStatus.Conflict, result.Status);
        Assert.NotNull((await sessions.FindByIdAsync(residualSession.Id))!.RevokedAt);
        Assert.Equal(SessionDenialStatus.Blocked, await denylist.CheckAsync(residualSession.Id));
        Assert.Empty(publicCache.EvictedTags);
        Assert.Empty(auditRepository.Items);
    }

    [Fact]
    public async Task SetStatusAsync_ReactivarSinSesionesResiduales_CambiaEstado()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("suspendida@uni.edu", status: AccountStatus.Suspended);
        await accounts.AddAsync(account);
        var sessions = new FakeRefreshSessionRepository();
        var service = CreateService(accounts, sessions);

        var result = await service.SetStatusAsync(Guid.NewGuid(), account.Id, suspender: false);

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(AccountStatus.Active, result.Value!.Status);
    }

    [Fact]
    public async Task SetStatusAsync_Reactivar_EvictaElCachePublicoParaQueLasPropiedadesReaparezcan()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("suspendida2@uni.edu", status: AccountStatus.Suspended);
        await accounts.AddAsync(account);
        var publicCache = new FakePublicCacheInvalidator();
        var service = CreateService(accounts, publicCache: publicCache);

        var result = await service.SetStatusAsync(Guid.NewGuid(), account.Id, suspender: false);

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Contains(
            UniHome.Application.Abstractions.Caching.PublicCacheTags.Exploration,
            publicCache.EvictedTags);
    }

    [Fact]
    public async Task SetStatusAsync_ReactivarConSesionResidual_RevocaAntesDeActivar()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create(
            "suspendida@uni.edu",
            status: AccountStatus.Suspended);
        await accounts.AddAsync(account);

        var sessions = new FakeRefreshSessionRepository();
        var residualSession = CreateSession(account.Id);
        await sessions.CreateAsync(residualSession);

        var denylist = new InMemorySessionDenylist();
        var service = CreateService(accounts, sessions, denylist);

        var result = await service.SetStatusAsync(Guid.NewGuid(), account.Id, suspender: false);

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(AccountStatus.Active, result.Value!.Status);

        var storedSession = await sessions.FindByIdAsync(residualSession.Id);
        Assert.NotNull(storedSession);
        Assert.NotNull(storedSession.RevokedAt);
        Assert.Equal(
            SessionDenialStatus.Blocked,
            await denylist.CheckAsync(residualSession.Id));
    }

    [Fact]
    public async Task SetStatusAsync_ReactivarSiFallaLaRevocacion_MantieneCuentaSuspendida()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create(
            "suspendida@uni.edu",
            status: AccountStatus.Suspended);
        await accounts.AddAsync(account);

        var sessions = new FakeRefreshSessionRepository
        {
            FailRevokeAll = true
        };
        await sessions.CreateAsync(CreateSession(account.Id));

        var service = CreateService(accounts, sessions);

        await Assert.ThrowsAsync<StorageUnavailableException>(
            () => service.SetStatusAsync(Guid.NewGuid(), account.Id, suspender: false));

        // La revocación corre antes de persistir el nuevo estado. Si falla, no se
        // escribe Active y la cuenta permanece suspendida en MongoDB.
        Assert.Equal(0, accounts.UpdateCalls);
    }

    [Fact]
    public async Task SetStatusAsync_CuentaInexistente_DevuelveNotFound()
    {
        var service = CreateService(new InMemoryAccountRepository());

        var result = await service.SetStatusAsync(Guid.NewGuid(), Guid.NewGuid(), suspender: true);

        Assert.Equal(OperationStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task SetStatusAsync_SuspenderUnaCuentaYaSuspendida_DevuelveValidationFailed()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu", status: AccountStatus.Suspended);
        await accounts.AddAsync(account);
        var service = CreateService(accounts);

        var result = await service.SetStatusAsync(Guid.NewGuid(), account.Id, suspender: true);

        Assert.Equal(OperationStatus.ValidationFailed, result.Status);
    }

    [Fact]
    public async Task SetStatusAsync_ReactivarUnaCuentaEliminada_DevuelveValidationFailed()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        account.Delete(Now);
        await accounts.AddAsync(account);
        var service = CreateService(accounts);

        var result = await service.SetStatusAsync(Guid.NewGuid(), account.Id, suspender: false);

        Assert.Equal(OperationStatus.ValidationFailed, result.Status);
    }

    [Fact]
    public async Task SetStatusAsync_UnAdminIntentaCambiarSuPropioEstado_DevuelveForbidden()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("admin@uni.edu");
        await accounts.AddAsync(account);
        var service = CreateService(accounts);

        var result = await service.SetStatusAsync(account.Id, account.Id, suspender: true);

        Assert.Equal(OperationStatus.Forbidden, result.Status);
        Assert.Equal(AccountStatus.Active, (await accounts.FindByIdAsync(account.Id))!.Status);
    }

    private static UniHome.Application.Identity.Sessions.RefreshSession CreateSession(Guid accountId) =>
        new(
            Guid.NewGuid(),
            accountId,
            "hash:session",
            Now,
            Now.AddDays(30),
            [],
            RevokedAt: null,
            RevokedReason: null,
            Now,
            Now);

    [Fact]
    public async Task SetStatusAsync_Suspender_CancelaSusVisitasActivasComoEstudianteYComoArrendador()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("visitas@uni.edu");
        await accounts.AddAsync(account);
        var visits = new InMemoryVisitRequestRepository();
        var date = new DateOnly(2026, 11, 20);
        var asStudent = VisitRequest.Create(Guid.NewGuid(), Guid.NewGuid(), account.Id, date, 10, null, Now);
        var asLandlord = VisitRequest.Create(Guid.NewGuid(), account.Id, Guid.NewGuid(), date, 11, null, Now);
        var others = VisitRequest.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), date, 12, null, Now);
        visits.Seed(asStudent);
        visits.Seed(asLandlord);
        visits.Seed(others);
        var service = CreateService(accounts, visits: visits);

        var result = await service.SetStatusAsync(Guid.NewGuid(), account.Id, suspender: true);

        Assert.Equal(OperationStatus.Success, result.Status);
        foreach (var id in new[] { asStudent.Id, asLandlord.Id })
        {
            var stored = await visits.FindByIdAsync(id);
            Assert.Equal(VisitStatus.Cancelada, stored!.Status);
            Assert.Equal(SetAccountStatusService.VisitCancellationReason, stored.CancelReason);
        }

        Assert.Equal(VisitStatus.Pendiente, (await visits.FindByIdAsync(others.Id))!.Status);
    }
}
