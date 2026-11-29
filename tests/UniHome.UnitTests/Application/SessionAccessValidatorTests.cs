using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Identity.Exceptions;
using UniHome.Application.Identity.Sessions;
using UniHome.Domain.Accounts;
using UniHome.UnitTests.TestSupport;

namespace UniHome.UnitTests.Application;

public sealed class SessionAccessValidatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Validate_RedisNotDenied_SesionActiva_DebePermitirValidandoMongo()
    {
        var account = AccountTestData.Create("ana@uni.edu");
        var session = CreateSession(account.Id, Now);
        var accounts = new InMemoryAccountRepository();
        await accounts.AddAsync(account);
        var sessions = new FakeRefreshSessionRepository();
        await sessions.CreateAsync(session);

        var result = await CreateService(
                sessions,
                accounts,
                SessionDenialStatus.NotDenied)
            .ValidateAsync(account.Id, session.Id);

        Assert.Equal(SessionAccessStatus.Allowed, result);
        Assert.Equal(1, sessions.FindAccessStateCalls);
        // No debe cargar documentos completos (historial de tokens usados ni
        // hash de contraseña).
        Assert.Equal(0, sessions.FindByIdCalls);
        Assert.Equal(1, accounts.FindAccessStateCalls);
        Assert.Equal(0, accounts.FindByIdCalls);
    }

    [Fact]
    public async Task Validate_RedisNotDenied_SesionRevocada_DebeDenegar()
    {
        var account = AccountTestData.Create("ana@uni.edu");
        var session = CreateSession(account.Id, Now, revokedAt: Now);
        var accounts = new InMemoryAccountRepository();
        await accounts.AddAsync(account);
        var sessions = new FakeRefreshSessionRepository();
        await sessions.CreateAsync(session);

        var result = await CreateService(
                sessions,
                accounts,
                SessionDenialStatus.NotDenied)
            .ValidateAsync(account.Id, session.Id);

        Assert.Equal(SessionAccessStatus.Denied, result);
    }

    [Fact]
    public async Task Validate_RedisNotDenied_SesionInexistente_DebeDenegar()
    {
        var account = AccountTestData.Create("ana@uni.edu");
        var accounts = new InMemoryAccountRepository();
        await accounts.AddAsync(account);
        var sessions = new FakeRefreshSessionRepository();

        var result = await CreateService(
                sessions,
                accounts,
                SessionDenialStatus.NotDenied)
            .ValidateAsync(account.Id, Guid.NewGuid());

        Assert.Equal(SessionAccessStatus.Denied, result);
    }

    [Fact]
    public async Task Validate_RedisNotDenied_SesionVencida_DebeDenegar()
    {
        var account = AccountTestData.Create("ana@uni.edu");
        var session = CreateSession(account.Id, Now, expiresAt: Now.AddMinutes(-1));
        var accounts = new InMemoryAccountRepository();
        await accounts.AddAsync(account);
        var sessions = new FakeRefreshSessionRepository();
        await sessions.CreateAsync(session);

        var result = await CreateService(
                sessions,
                accounts,
                SessionDenialStatus.NotDenied)
            .ValidateAsync(account.Id, session.Id);

        Assert.Equal(SessionAccessStatus.Denied, result);
    }

    [Fact]
    public async Task Validate_RedisNotDenied_SesionDeOtraCuenta_DebeDenegar()
    {
        var account = AccountTestData.Create("ana@uni.edu");
        var session = CreateSession(Guid.NewGuid(), Now);
        var accounts = new InMemoryAccountRepository();
        await accounts.AddAsync(account);
        var sessions = new FakeRefreshSessionRepository();
        await sessions.CreateAsync(session);

        var result = await CreateService(
                sessions,
                accounts,
                SessionDenialStatus.NotDenied)
            .ValidateAsync(account.Id, session.Id);

        Assert.Equal(SessionAccessStatus.Denied, result);
    }

    [Fact]
    public async Task Validate_RedisBlocked_DebeDenegarSinConsultarSesionMongo()
    {
        var account = AccountTestData.Create("ana@uni.edu");
        var accounts = new InMemoryAccountRepository();
        await accounts.AddAsync(account);
        var sessions = new FakeRefreshSessionRepository();

        var result = await CreateService(
                sessions,
                accounts,
                SessionDenialStatus.Blocked)
            .ValidateAsync(account.Id, Guid.NewGuid());

        Assert.Equal(SessionAccessStatus.Denied, result);
        Assert.Equal(0, sessions.FindAccessStateCalls);
    }

    [Fact]
    public async Task Validate_RedisUnavailable_SesionActiva_DebePermitirConMongo()
    {
        var account = AccountTestData.Create("ana@uni.edu");
        var session = CreateSession(account.Id, Now);
        var accounts = new InMemoryAccountRepository();
        await accounts.AddAsync(account);
        var sessions = new FakeRefreshSessionRepository();
        await sessions.CreateAsync(session);

        var result = await CreateService(
                sessions,
                accounts,
                SessionDenialStatus.Unavailable)
            .ValidateAsync(account.Id, session.Id);

        Assert.Equal(SessionAccessStatus.Allowed, result);
        Assert.Equal(1, sessions.FindAccessStateCalls);
    }

    [Fact]
    public async Task Validate_RedisUnavailable_SesionRevocada_DebeDenegar()
    {
        var account = AccountTestData.Create("ana@uni.edu");
        var session = CreateSession(account.Id, Now, revokedAt: Now);
        var accounts = new InMemoryAccountRepository();
        await accounts.AddAsync(account);
        var sessions = new FakeRefreshSessionRepository();
        await sessions.CreateAsync(session);

        var result = await CreateService(
                sessions,
                accounts,
                SessionDenialStatus.Unavailable)
            .ValidateAsync(account.Id, session.Id);

        Assert.Equal(SessionAccessStatus.Denied, result);
    }

    [Fact]
    public async Task Validate_RedisUnavailable_SesionInexistente_DebeDenegar()
    {
        var account = AccountTestData.Create("ana@uni.edu");
        var accounts = new InMemoryAccountRepository();
        await accounts.AddAsync(account);
        var sessions = new FakeRefreshSessionRepository();

        var result = await CreateService(
                sessions,
                accounts,
                SessionDenialStatus.Unavailable)
            .ValidateAsync(account.Id, Guid.NewGuid());

        Assert.Equal(SessionAccessStatus.Denied, result);
    }

    [Fact]
    public async Task Validate_RedisUnavailable_SesionVencida_DebeDenegar()
    {
        var account = AccountTestData.Create("ana@uni.edu");
        var session = CreateSession(account.Id, Now, expiresAt: Now.AddMinutes(-1));
        var accounts = new InMemoryAccountRepository();
        await accounts.AddAsync(account);
        var sessions = new FakeRefreshSessionRepository();
        await sessions.CreateAsync(session);

        var result = await CreateService(
                sessions,
                accounts,
                SessionDenialStatus.Unavailable)
            .ValidateAsync(account.Id, session.Id);

        Assert.Equal(SessionAccessStatus.Denied, result);
    }

    [Fact]
    public async Task Validate_RedisUnavailable_SesionDeOtraCuenta_DebeDenegar()
    {
        var account = AccountTestData.Create("ana@uni.edu");
        var session = CreateSession(Guid.NewGuid(), Now);
        var accounts = new InMemoryAccountRepository();
        await accounts.AddAsync(account);
        var sessions = new FakeRefreshSessionRepository();
        await sessions.CreateAsync(session);

        var result = await CreateService(
                sessions,
                accounts,
                SessionDenialStatus.Unavailable)
            .ValidateAsync(account.Id, session.Id);

        Assert.Equal(SessionAccessStatus.Denied, result);
    }

    [Fact]
    public async Task Validate_RedisUnavailable_CuentaSuspendida_DebeDenegar()
    {
        var account = AccountTestData.Create("ana@uni.edu", status: AccountStatus.Suspended);
        var session = CreateSession(account.Id, Now);
        var accounts = new InMemoryAccountRepository();
        await accounts.AddAsync(account);
        var sessions = new FakeRefreshSessionRepository();
        await sessions.CreateAsync(session);

        var result = await CreateService(
                sessions,
                accounts,
                SessionDenialStatus.Unavailable)
            .ValidateAsync(account.Id, session.Id);

        Assert.Equal(SessionAccessStatus.Denied, result);
    }

    [Fact]
    public async Task Validate_DosInstanciasConDenylistDistinta_DebenDenegarLaSesionRevocada()
    {
        var account = AccountTestData.Create("ana@uni.edu");
        var session = CreateSession(account.Id, Now, revokedAt: Now);
        var accounts = new InMemoryAccountRepository();
        await accounts.AddAsync(account);
        var sessions = new FakeRefreshSessionRepository();
        await sessions.CreateAsync(session);

        var instanceWithRedisNotDenied = CreateService(
            sessions,
            accounts,
            SessionDenialStatus.NotDenied);
        var instanceWithRedisUnavailable = CreateService(
            sessions,
            accounts,
            SessionDenialStatus.Unavailable);

        Assert.Equal(
            SessionAccessStatus.Denied,
            await instanceWithRedisNotDenied.ValidateAsync(account.Id, session.Id));
        Assert.Equal(
            SessionAccessStatus.Denied,
            await instanceWithRedisUnavailable.ValidateAsync(account.Id, session.Id));
    }

    [Fact]
    public async Task Validate_MongoNoDisponible_DebeLanzarStorageUnavailable()
    {
        var account = AccountTestData.Create("ana@uni.edu");
        var accounts = new InMemoryAccountRepository();
        await accounts.AddAsync(account);

        var service = new SessionAccessValidator(
            new StubSessionDenylist(SessionDenialStatus.Unavailable),
            new FailingSessionRepository(),
            accounts,
            new FixedClock(Now));

        await Assert.ThrowsAsync<StorageUnavailableException>(() =>
            service.ValidateAsync(account.Id, Guid.NewGuid()));
    }

    private static SessionAccessValidator CreateService(
        FakeRefreshSessionRepository sessions,
        InMemoryAccountRepository accounts,
        SessionDenialStatus denylistStatus) =>
        new(
            new StubSessionDenylist(denylistStatus),
            sessions,
            accounts,
            new FixedClock(Now));

    private static RefreshSession CreateSession(
        Guid accountId,
        DateTimeOffset now,
        DateTimeOffset? revokedAt = null,
        DateTimeOffset? expiresAt = null) => new(
        Guid.NewGuid(),
        accountId,
        "hash:refresh",
        now,
        expiresAt ?? now.AddDays(30),
        [],
        revokedAt,
        revokedAt is null ? null : "test",
        now,
        now);

    private sealed class StubSessionDenylist(SessionDenialStatus status) : ISessionDenylist
    {
        public Task DenyAsync(
            Guid sessionId,
            TimeSpan ttl,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<SessionDenialStatus> CheckAsync(
            Guid sessionId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(status);
    }

    private sealed class FailingSessionRepository : IRefreshSessionRepository
    {
        public Task CreateAsync(
            RefreshSession session,
            CancellationToken cancellationToken = default) =>
            throw new StorageUnavailableException();

        public Task<RefreshSession?> FindByIdAsync(
            Guid sessionId,
            CancellationToken cancellationToken = default) =>
            throw new StorageUnavailableException();

        public Task<SessionAccessState?> FindAccessStateAsync(
            Guid sessionId,
            CancellationToken cancellationToken = default) =>
            throw new StorageUnavailableException();

        public Task<bool> TryRotateAsync(
            Guid sessionId,
            string currentTokenHash,
            string newTokenHash,
            DateTimeOffset now,
            DateTimeOffset newExpiresAt,
            CancellationToken cancellationToken = default) =>
            throw new StorageUnavailableException();

        public Task<bool> RevokeAsync(
            Guid sessionId,
            Guid accountId,
            DateTimeOffset now,
            string reason,
            CancellationToken cancellationToken = default) =>
            throw new StorageUnavailableException();

        public Task RevokeFamilyAsync(
            Guid sessionId,
            DateTimeOffset now,
            string reason,
            CancellationToken cancellationToken = default) =>
            throw new StorageUnavailableException();

        public Task<IReadOnlyList<Guid>> RevokeAllForAccountAsync(
            Guid accountId,
            DateTimeOffset now,
            string reason,
            CancellationToken cancellationToken = default) =>
            throw new StorageUnavailableException();
    }
}
