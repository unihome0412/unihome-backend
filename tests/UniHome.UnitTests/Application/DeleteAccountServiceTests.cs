using UniHome.Domain.Visits;
using UniHome.Application.AdminAudit;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Identity.DeleteAccount;
using UniHome.Application.OccupancyLinks;
using UniHome.Domain.AdminAudit;
using UniHome.Domain.Devices;
using UniHome.Domain.Accounts;
using UniHome.Domain.OccupancyLinks;
using UniHome.Domain.Properties;
using UniHome.Domain.Units;
using UniHome.Infrastructure.Redis;
using UniHome.UnitTests.TestSupport;

namespace UniHome.UnitTests.Application;

public sealed class DeleteAccountServiceTests
{
    private const string Password = "ClaveSegura1";
    private static readonly DateTimeOffset Now = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Delete_ConContrasenaCorrectaYConfirmacion_EliminaYRevocaSesiones()
    {
        var repository = new InMemoryAccountRepository();
        var sessions = new FakeRefreshSessionRepository();
        var account = CreateActiveAccount("ana@uni.edu");
        await repository.AddAsync(account);

        var firstSession = CreateSession(Guid.NewGuid(), account.Id);
        var secondSession = CreateSession(Guid.NewGuid(), account.Id);
        var otherAccountSession = CreateSession(Guid.NewGuid(), Guid.NewGuid());
        await sessions.CreateAsync(firstSession);
        await sessions.CreateAsync(secondSession);
        await sessions.CreateAsync(otherAccountSession);

        var denylist = new InMemorySessionDenylist();
        var service = CreateService(repository, sessions, denylist: denylist);
        var result = await service.DeleteAsync(
            new DeleteAccountCommand(account.Id, Password, ConfirmedDataLoss: true));

        Assert.True(result.Succeeded);
        Assert.Equal(DeleteAccountStatus.Deleted, result.Status);

        var stored = await repository.FindByIdAsync(account.Id);
        Assert.Equal(AccountStatus.Deleted, stored!.Status);
        Assert.Equal(Now, stored.DeletedAt);

        Assert.NotNull((await sessions.FindByIdAsync(firstSession.Id))!.RevokedAt);
        Assert.NotNull((await sessions.FindByIdAsync(secondSession.Id))!.RevokedAt);
        Assert.Null((await sessions.FindByIdAsync(otherAccountSession.Id))!.RevokedAt);

        Assert.Equal(
            SessionDenialStatus.Blocked,
            await denylist.CheckAsync(firstSession.Id));
        Assert.Equal(
            SessionDenialStatus.Blocked,
            await denylist.CheckAsync(secondSession.Id));
        Assert.Equal(
            SessionDenialStatus.NotDenied,
            await denylist.CheckAsync(otherAccountSession.Id));
    }

    [Fact]
    public async Task Delete_ConContrasenaCorrectaYConfirmacion_RegistraLaBitacoraDeEliminacion()
    {
        var repository = new InMemoryAccountRepository();
        var sessions = new FakeRefreshSessionRepository();
        var account = CreateActiveAccount("ana4@uni.edu");
        await repository.AddAsync(account);
        var auditRepository = new FakeAdminAuditRepository();

        var service = CreateService(repository, sessions, auditRepository: auditRepository);
        var result = await service.DeleteAsync(
            new DeleteAccountCommand(account.Id, Password, ConfirmedDataLoss: true));

        Assert.Equal(DeleteAccountStatus.Deleted, result.Status);
        var entry = Assert.Single(auditRepository.Items);
        Assert.Equal(account.Id, entry.ActorAccountId);
        Assert.Equal(account.Id, entry.TargetAccountId);
        Assert.Equal(AdminAuditAction.CuentaEliminada, entry.Action);
    }

    [Fact]
    public async Task Delete_SinInquilinosActivos_VenceInvitacionesVigentesYEvictaElCachePublico()
    {
        var repository = new InMemoryAccountRepository();
        var sessions = new FakeRefreshSessionRepository();
        var account = CreateActiveAccount("duena@uni.edu");
        await repository.AddAsync(account);

        var unit = UniHome.UnitTests.Application.ExplorationTestData.CreateUnit(
            account.Id, Guid.NewGuid(), 1000);
        var units = new FakeUnitRepository();
        units.Items.Add(unit);
        var invitations = new FakeUnitInvitationRepository();
        var invitation = UnitInvitation.Create(unit.Id, "ABCD1234", Now);
        await invitations.AddAsync(invitation);
        var publicCache = new FakePublicCacheInvalidator();

        var service = CreateService(
            repository, sessions, units: units, invitations: invitations, publicCache: publicCache);
        var result = await service.DeleteAsync(
            new DeleteAccountCommand(account.Id, Password, ConfirmedDataLoss: true));

        Assert.Equal(DeleteAccountStatus.Deleted, result.Status);
        var stored = await invitations.FindByCodeAsync("ABCD1234");
        Assert.True(stored!.IsExpired(Now));
        Assert.Contains(
            UniHome.Application.Abstractions.Caching.PublicCacheTags.Exploration,
            publicCache.EvictedTags);
    }

    [Fact]
    public async Task Delete_ConContrasenaIncorrecta_DevuelveIncorrectPasswordSinMutarNada()
    {
        var repository = new InMemoryAccountRepository();
        var sessions = new FakeRefreshSessionRepository();
        var account = CreateActiveAccount("ana@uni.edu");
        await repository.AddAsync(account);
        var session = CreateSession(Guid.NewGuid(), account.Id);
        await sessions.CreateAsync(session);

        var service = CreateService(repository, sessions);
        var result = await service.DeleteAsync(
            new DeleteAccountCommand(account.Id, "OtraClave1", ConfirmedDataLoss: true));

        Assert.Equal(DeleteAccountStatus.IncorrectPassword, result.Status);

        var stored = await repository.FindByIdAsync(account.Id);
        Assert.Equal(AccountStatus.Active, stored!.Status);
        Assert.Null((await sessions.FindByIdAsync(session.Id))!.RevokedAt);
    }

    [Fact]
    public async Task Delete_SinConfirmacion_DevuelveConfirmationMissingSinComprobarContrasena()
    {
        var repository = new InMemoryAccountRepository();
        var sessions = new FakeRefreshSessionRepository();
        var account = CreateActiveAccount("ana@uni.edu");
        await repository.AddAsync(account);

        var hasher = new RecordingPasswordHasher();
        var unitRepo = new FakeUnitRepository();
        var service = new DeleteAccountService(
            repository,
            hasher,
            sessions,
            new InMemorySessionDenylist(),
            new FixedAuthTokenSettings(),
            new FakeOccupancyLinkRepository(),
            unitRepo,
            new UnitAvailabilityRecalculator(unitRepo),
            new FakeUnitInvitationRepository(),
            new FakePublicCacheInvalidator(),
            new AdminAuditRecorder(new FakeAdminAuditRepository(), new FixedClock(Now)),
            new FakeAdminAccessChecker(),
            new FixedClock(Now),
            new FakeDevicePushTokenRepository(),
            new InMemoryVisitRequestRepository());

        var result = await service.DeleteAsync(
            new DeleteAccountCommand(account.Id, Password, ConfirmedDataLoss: false));

        Assert.Equal(DeleteAccountStatus.ConfirmationMissing, result.Status);
        Assert.Empty(hasher.VerifyCalls);

        var stored = await repository.FindByIdAsync(account.Id);
        Assert.Equal(AccountStatus.Active, stored!.Status);
    }

    [Fact]
    public async Task Delete_SobreCuentaYaEliminada_DevuelveAccountNotFound()
    {
        var repository = new InMemoryAccountRepository();
        var sessions = new FakeRefreshSessionRepository();
        var account = CreateActiveAccount("ana@uni.edu");
        account.Delete(Now);
        await repository.AddAsync(account);

        var service = CreateService(repository, sessions);
        var result = await service.DeleteAsync(
            new DeleteAccountCommand(account.Id, Password, ConfirmedDataLoss: true));

        Assert.Equal(DeleteAccountStatus.AccountNotFound, result.Status);
    }

    [Fact]
    public async Task Delete_ConCuentaInexistente_DevuelveAccountNotFound()
    {
        var repository = new InMemoryAccountRepository();
        var sessions = new FakeRefreshSessionRepository();
        var service = CreateService(repository, sessions);

        var result = await service.DeleteAsync(
            new DeleteAccountCommand(Guid.NewGuid(), Password, ConfirmedDataLoss: true));

        Assert.Equal(DeleteAccountStatus.AccountNotFound, result.Status);
    }

    [Fact]
    public async Task Delete_ConVinculoDeOcupacionActivo_DesvinculaYLiberaCupoDeLaUnidad()
    {
        var repository = new InMemoryAccountRepository();
        var sessions = new FakeRefreshSessionRepository();
        var account = CreateActiveAccount("inquilina@uni.edu");
        await repository.AddAsync(account);

        var unit = Unit.Restore(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            UnitType.Habitacion,
            Occupancy.Individual,
            1,
            3000m,
            12m,
            ForWhom.Mixto,
            BathroomType.Privado,
            FurnitureType.Amueblado,
            furnitureItems: null,
            template: null,
            zoneInfo: null,
            rules: null,
            services: null,
            photos: null,
            PublicationState.Aprobada,
            Now,
            availability: UnitAvailability.Ocupado,
            occupiedPlaces: 1);

        var units = new FakeUnitRepository();
        units.Items.Add(unit);

        var occupancyLinks = new FakeOccupancyLinkRepository();
        occupancyLinks.Items.Add(OccupancyLink.CreateActive(account.Id, unit.Id, Now));

        var service = CreateService(repository, sessions, occupancyLinks: occupancyLinks, units: units);
        var result = await service.DeleteAsync(
            new DeleteAccountCommand(account.Id, Password, ConfirmedDataLoss: true));

        Assert.True(result.Succeeded);
        Assert.Equal(DeleteAccountStatus.Deleted, result.Status);

        var stored = await repository.FindByIdAsync(account.Id);
        Assert.Equal(AccountStatus.Deleted, stored!.Status);
        Assert.Null(await repository.FindByEmailAsync(EmailAddress.Create("inquilina@uni.edu")));
        Assert.False(await occupancyLinks.HasActiveLinkAsync(account.Id));
        Assert.Empty(await occupancyLinks.ListActiveByUnitAsync(unit.Id));
        Assert.Equal(0, unit.OccupiedPlaces);
        Assert.Equal(UnitAvailability.Disponible, unit.Availability);
    }

    [Fact]
    public async Task Delete_ConPropiedadConInquilinosActivos_DesvinculaInquilinosYVenceInvitaciones()
    {
        var repository = new InMemoryAccountRepository();
        var sessions = new FakeRefreshSessionRepository();
        var account = CreateActiveAccount("propietaria@uni.edu");
        await repository.AddAsync(account);

        var tenantId = Guid.NewGuid();
        var unit = Unit.Restore(
            Guid.NewGuid(),
            Guid.NewGuid(),
            account.Id,
            Guid.NewGuid(),
            UnitType.Habitacion,
            Occupancy.Compartida,
            3,
            1500m,
            12m,
            ForWhom.Mixto,
            BathroomType.Compartido,
            FurnitureType.SinMuebles,
            furnitureItems: null,
            template: null,
            zoneInfo: null,
            rules: null,
            services: null,
            photos: null,
            PublicationState.Aprobada,
            Now,
            availability: UnitAvailability.Disponible,
            occupiedPlaces: 1);

        var units = new FakeUnitRepository();
        units.Items.Add(unit);

        var occupancyLinks = new FakeOccupancyLinkRepository();
        occupancyLinks.Items.Add(OccupancyLink.CreateActive(tenantId, unit.Id, Now));

        var invitations = new FakeUnitInvitationRepository();
        await invitations.AddAsync(UnitInvitation.Create(unit.Id, "DEL12345", Now));

        var service = CreateService(
            repository,
            sessions,
            occupancyLinks: occupancyLinks,
            units: units,
            invitations: invitations);
        var result = await service.DeleteAsync(
            new DeleteAccountCommand(account.Id, Password, ConfirmedDataLoss: true));

        Assert.True(result.Succeeded);
        Assert.Equal(DeleteAccountStatus.Deleted, result.Status);

        var stored = await repository.FindByIdAsync(account.Id);
        Assert.Equal(AccountStatus.Deleted, stored!.Status);
        Assert.Null(await repository.FindByEmailAsync(EmailAddress.Create("propietaria@uni.edu")));
        Assert.False(await occupancyLinks.HasActiveLinkAsync(tenantId));
        Assert.Empty(await occupancyLinks.ListActiveByUnitAsync(unit.Id));
        Assert.Equal(0, unit.OccupiedPlaces);
        var storedInvitation = await invitations.FindByCodeAsync("DEL12345");
        Assert.True(storedInvitation!.IsExpired(Now));
    }

    [Fact]
    public async Task Delete_ConCuentaAdministrativa_DevuelveAdminCannotSelfDeleteSinEliminar()
    {
        var repository = new InMemoryAccountRepository();
        var sessions = new FakeRefreshSessionRepository();
        var account = CreateActiveAccount("admin@uni.edu");
        await repository.AddAsync(account);

        var adminAccess = new FakeAdminAccessChecker();
        adminAccess.AdminAccountIds.Add(account.Id);

        var service = CreateService(repository, sessions, adminAccess: adminAccess);
        var result = await service.DeleteAsync(
            new DeleteAccountCommand(account.Id, Password, ConfirmedDataLoss: true));

        Assert.False(result.Succeeded);
        Assert.Equal(DeleteAccountStatus.AdminCannotSelfDelete, result.Status);

        var stored = await repository.FindByIdAsync(account.Id);
        Assert.Equal(AccountStatus.Active, stored!.Status);
    }

    private static DeleteAccountService CreateService(
        InMemoryAccountRepository repository,
        FakeRefreshSessionRepository sessions,
        FakeOccupancyLinkRepository? occupancyLinks = null,
        FakeUnitRepository? units = null,
        FakeAdminAccessChecker? adminAccess = null,
        InMemorySessionDenylist? denylist = null,
        FakeUnitInvitationRepository? invitations = null,
        FakePublicCacheInvalidator? publicCache = null,
        FakeAdminAuditRepository? auditRepository = null,
        FakeDevicePushTokenRepository? pushTokens = null,
        InMemoryVisitRequestRepository? visits = null)
    {
        var resolvedUnits = units ?? new FakeUnitRepository();
        return new(
            repository,
            new RecordingPasswordHasher(),
            sessions,
            denylist ?? new InMemorySessionDenylist(),
            new FixedAuthTokenSettings(),
            occupancyLinks ?? new FakeOccupancyLinkRepository(),
            resolvedUnits,
            new UnitAvailabilityRecalculator(resolvedUnits),
            invitations ?? new FakeUnitInvitationRepository(),
            publicCache ?? new FakePublicCacheInvalidator(),
            new AdminAuditRecorder(auditRepository ?? new FakeAdminAuditRepository(), new FixedClock(Now)),
            adminAccess ?? new FakeAdminAccessChecker(),
            new FixedClock(Now),
            pushTokens ?? new FakeDevicePushTokenRepository(),
            visits ?? new InMemoryVisitRequestRepository());
    }

    private static Account CreateActiveAccount(string email) =>
        Account.Restore(
            Guid.NewGuid(),
            "Ana López",
            EmailAddress.Create(email),
            new DateOnly(2004, 5, 10),
            Gender.Mujer,
            $"hash:{Password}",
            new PrivacyAcceptance("2026-01", Now),
            AccountStatus.Active,
            isEmailConfirmed: true,
            Now,
            Now,
            emailVerification: null,
            verificationResendAttempts: []);

    private static UniHome.Application.Identity.Sessions.RefreshSession CreateSession(
        Guid sessionId, Guid accountId) =>
        new(
            sessionId,
            accountId,
            $"hash:{sessionId:N}",
            Now,
            Now.AddDays(30),
            [],
            RevokedAt: null,
            RevokedReason: null,
            Now,
            Now);

    [Fact]
    public async Task Delete_Exitoso_BorraTodosLosTokensPushDeLaCuentaYConservaLosAjenos()
    {
        var repository = new InMemoryAccountRepository();
        var sessions = new FakeRefreshSessionRepository();
        var account = CreateActiveAccount("ana@uni.edu");
        await repository.AddAsync(account);

        var pushTokens = new FakeDevicePushTokenRepository();
        var otherAccountId = Guid.NewGuid();
        await pushTokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[ana-1]", account.Id, PushPlatform.Android, Now));
        await pushTokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[ana-2]", account.Id, PushPlatform.Ios, Now));
        await pushTokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[otra]", otherAccountId, PushPlatform.Android, Now));

        var service = CreateService(repository, sessions, pushTokens: pushTokens);
        var result = await service.DeleteAsync(
            new DeleteAccountCommand(account.Id, Password, ConfirmedDataLoss: true));

        Assert.Equal(DeleteAccountStatus.Deleted, result.Status);
        Assert.Empty(await pushTokens.ListByAccountAsync(account.Id));
        Assert.Single(await pushTokens.ListByAccountAsync(otherAccountId));
    }

    [Fact]
    public async Task Delete_ContrasenaIncorrecta_ConservaLosTokensPush()
    {
        var repository = new InMemoryAccountRepository();
        var sessions = new FakeRefreshSessionRepository();
        var account = CreateActiveAccount("ana@uni.edu");
        await repository.AddAsync(account);

        var pushTokens = new FakeDevicePushTokenRepository();
        await pushTokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[ana-1]", account.Id, PushPlatform.Android, Now));

        var service = CreateService(repository, sessions, pushTokens: pushTokens);
        var result = await service.DeleteAsync(
            new DeleteAccountCommand(account.Id, "OtraClave1", ConfirmedDataLoss: true));

        Assert.Equal(DeleteAccountStatus.IncorrectPassword, result.Status);
        Assert.Single(await pushTokens.ListByAccountAsync(account.Id));
    }

    [Fact]
    public async Task DeleteAsync_CancelaSusVisitasActivasComoEstudianteYComoArrendador()
    {
        var repository = new InMemoryAccountRepository();
        var sessions = new FakeRefreshSessionRepository();
        var account = CreateActiveAccount("borrar.visitas@uni.edu");
        await repository.AddAsync(account);
        var visits = new InMemoryVisitRequestRepository();
        var date = new DateOnly(2026, 11, 20);
        var asStudent = VisitRequest.Create(Guid.NewGuid(), Guid.NewGuid(), account.Id, date, 10, null, Now);
        var asLandlord = VisitRequest.Create(Guid.NewGuid(), account.Id, Guid.NewGuid(), date, 18, null, Now);
        visits.Seed(asStudent);
        visits.Seed(asLandlord);
        var service = CreateService(repository, sessions, visits: visits);

        var result = await service.DeleteAsync(new DeleteAccountCommand(account.Id, Password, ConfirmedDataLoss: true));

        Assert.True(result.Succeeded);
        Assert.All(visits.All, visit =>
        {
            Assert.Equal(VisitStatus.Cancelada, visit.Status);
            Assert.False(visit.IsActive);
        });
    }
}
