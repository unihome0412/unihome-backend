using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Identity.Exceptions;
using UniHome.Application.Identity.Sessions;
using UniHome.Domain.Accounts;

namespace UniHome.IntegrationTests.TestSupport;

/// <summary>
/// Envuelve el repositorio en memoria y permite forzar un conflicto de versión
/// en la siguiente escritura. Sirve para ejercer las ramas 409 de los
/// controladores y servicios sin depender de una carrera real entre peticiones.
/// </summary>
public sealed class ConflictOnUpdateAccountRepository : IAccountRepository
{
    private readonly IAccountRepository _inner;
    private int _failNextUpdate;

    public ConflictOnUpdateAccountRepository(IAccountRepository inner)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    }

    public void FailNextUpdate() => Interlocked.Exchange(ref _failNextUpdate, 1);

    public Task AddAsync(Account account, CancellationToken cancellationToken = default) =>
        _inner.AddAsync(account, cancellationToken);

    public Task<Account?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        _inner.FindByIdAsync(id, cancellationToken);

    public Task<AccountAccessState?> FindAccessStateAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        _inner.FindAccessStateAsync(id, cancellationToken);

    public Task<Account?> FindByEmailAsync(
        EmailAddress email,
        CancellationToken cancellationToken = default) =>
        _inner.FindByEmailAsync(email, cancellationToken);

    public Task UpdateAsync(Account account, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _failNextUpdate, 0) == 1)
        {
            throw new AccountConcurrencyException();
        }

        return _inner.UpdateAsync(account, cancellationToken);
    }

    public Task<bool> TryChangePasswordAsync(
        Guid accountId,
        string expectedPasswordHash,
        string newPasswordHash,
        CancellationToken cancellationToken = default) =>
        _inner.TryChangePasswordAsync(
            accountId,
            expectedPasswordHash,
            newPasswordHash,
            cancellationToken);

    public Task<IReadOnlyList<Account>> SearchAsync(
        string? query,
        CancellationToken cancellationToken = default) =>
        _inner.SearchAsync(query, cancellationToken);

    public Task<IReadOnlySet<Guid>> ListBlockedIdsAsync(
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken = default) =>
        _inner.ListBlockedIdsAsync(accountIds, cancellationToken);
}
