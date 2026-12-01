using UniHome.Application.Identity.Abstractions;
using UniHome.IntegrationTests.TestSupport;

namespace UniHome.IntegrationTests;

public sealed class ConflictOnUpdateApiFactory : UniHomeApiFactory
{
    public ConflictOnUpdateAccountRepository AccountsWithConflict { get; }

    public ConflictOnUpdateApiFactory()
    {
        AccountsWithConflict = new ConflictOnUpdateAccountRepository(base.Accounts);
    }

    protected override IAccountRepository? AccountRepositoryOverride =>
        AccountsWithConflict;
}
