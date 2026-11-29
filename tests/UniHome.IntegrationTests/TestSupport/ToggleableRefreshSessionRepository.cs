using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Identity.Exceptions;
using UniHome.Application.Identity.Sessions;

namespace UniHome.IntegrationTests.TestSupport;

/// <summary>Delegado del repositorio de sesiones que puede simular MongoDB caído.</summary>
public sealed class ToggleableRefreshSessionRepository : IRefreshSessionRepository
{
    private readonly IRefreshSessionRepository _inner;

    public ToggleableRefreshSessionRepository(IRefreshSessionRepository inner)
    {
        _inner = inner;
    }

    public bool FailFindById { get; set; }

    private int _findByIdCalls;
    private int _findAccessStateCalls;

    public int FindByIdCalls => Volatile.Read(ref _findByIdCalls);

    public int FindAccessStateCalls => Volatile.Read(ref _findAccessStateCalls);

    public Task CreateAsync(
        RefreshSession session,
        CancellationToken cancellationToken = default) =>
        _inner.CreateAsync(session, cancellationToken);

    public Task<RefreshSession?> FindByIdAsync(
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _findByIdCalls);

        return FailFindById
            ? throw new StorageUnavailableException()
            : _inner.FindByIdAsync(sessionId, cancellationToken);
    }

    public Task<SessionAccessState?> FindAccessStateAsync(
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _findAccessStateCalls);

        return FailFindById
            ? throw new StorageUnavailableException()
            : _inner.FindAccessStateAsync(sessionId, cancellationToken);
    }

    public Task<bool> TryRotateAsync(
        Guid sessionId,
        string currentTokenHash,
        string newTokenHash,
        DateTimeOffset now,
        DateTimeOffset newExpiresAt,
        CancellationToken cancellationToken = default) =>
        _inner.TryRotateAsync(
            sessionId,
            currentTokenHash,
            newTokenHash,
            now,
            newExpiresAt,
            cancellationToken);

    public Task<bool> RevokeAsync(
        Guid sessionId,
        Guid accountId,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken = default) =>
        _inner.RevokeAsync(sessionId, accountId, now, reason, cancellationToken);

    public Task RevokeFamilyAsync(
        Guid sessionId,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken = default) =>
        _inner.RevokeFamilyAsync(sessionId, now, reason, cancellationToken);

    public Task<IReadOnlyList<Guid>> RevokeAllForAccountAsync(
        Guid accountId,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken = default) =>
        _inner.RevokeAllForAccountAsync(accountId, now, reason, cancellationToken);

    public void ResetCounters()
    {
        Interlocked.Exchange(ref _findByIdCalls, 0);
        Interlocked.Exchange(ref _findAccessStateCalls, 0);
    }
}
