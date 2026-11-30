using UniHome.Application.Identity.Exceptions;
using UniHome.Domain.Accounts;
using UniHome.UnitTests.TestSupport;

namespace UniHome.UnitTests.Application;

public sealed class AccountConcurrencyTests
{
    [Fact]
    public async Task CambioDeContrasena_IncrementaVersionEInvalidaEscrituraObsoleta()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("concurrencia@uni.edu");
        await accounts.AddAsync(account);
        var stale = AccountTestData.WithStatus(account, AccountStatus.Active);

        var changed = await accounts.TryChangePasswordAsync(
            account.Id,
            account.PasswordHash,
            "hash:NuevaClave1");

        Assert.True(changed);
        await Assert.ThrowsAsync<AccountConcurrencyException>(
            () => accounts.UpdateAsync(stale));

        var current = await accounts.FindByIdAsync(account.Id);
        Assert.NotNull(current);
        Assert.Equal("hash:NuevaClave1", current.PasswordHash);
        Assert.True(current.Version > stale.Version);
    }
}
