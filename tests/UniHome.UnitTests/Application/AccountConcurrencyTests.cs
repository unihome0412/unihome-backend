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

    [Fact]
    public void Restore_ConVersionInvalida_DebeRechazarse()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => AccountTestData.Create("version.invalida@uni.edu", version: 0));
    }

    [Fact]
    public void MarkPersisted_NoDebeRetrocederLaVersion()
    {
        var account = AccountTestData.Create("version@uni.edu");

        Assert.Throws<ArgumentOutOfRangeException>(
            () => account.MarkPersisted(account.Version));

        account.MarkPersisted(account.Version + 1);
        Assert.Equal(2, account.Version);
    }
}
