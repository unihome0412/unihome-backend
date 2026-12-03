using UniHome.Application.Common;
using UniHome.Application.Profiles;
using UniHome.Domain.Accounts;
using UniHome.UnitTests.TestSupport;

namespace UniHome.UnitTests.Application;

public sealed class UpdateMyProfileServiceTests
{
    [Fact]
    public async Task UpdateAsync_SoloNombre_ActualizaNombreYConservaTelefono()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        account.ChangePhone(PhoneNumber.Create("+525512345678"));
        await accounts.AddAsync(account);
        var service = new UpdateMyProfileService(accounts);

        var result = await service.UpdateAsync(
            account.Id,
            new UpdateMyProfileCommand(
                HasFullName: true,
                FullName: "  Ana María López  ",
                HasPhone: false,
                Phone: null));

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal("Ana María López", account.FullName);
        Assert.Equal("+525512345678", account.Phone?.Value);
        Assert.Equal(1, accounts.UpdateCalls);
    }

    [Fact]
    public async Task UpdateAsync_TelefonoNulo_LoEliminaSinTocarElNombre()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        account.ChangePhone(PhoneNumber.Create("+525512345678"));
        await accounts.AddAsync(account);
        var service = new UpdateMyProfileService(accounts);

        var result = await service.UpdateAsync(
            account.Id,
            new UpdateMyProfileCommand(
                HasFullName: false,
                FullName: null,
                HasPhone: true,
                Phone: null));

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal("Ana López", account.FullName);
        Assert.Null(account.Phone);
        Assert.Equal(1, accounts.UpdateCalls);
    }

    [Fact]
    public async Task UpdateAsync_SinCampos_DevuelveValidationFailedYNoLeeLaCuenta()
    {
        var accounts = new InMemoryAccountRepository();
        var service = new UpdateMyProfileService(accounts);

        var result = await service.UpdateAsync(
            Guid.NewGuid(),
            new UpdateMyProfileCommand(false, null, false, null));

        Assert.Equal(OperationStatus.ValidationFailed, result.Status);
        Assert.Contains("solicitud", result.ValidationErrors.Keys);
        Assert.Equal(0, accounts.FindByIdCalls);
    }

    [Fact]
    public async Task UpdateAsync_NombreNulo_DevuelveValidationFailedYSinEscribir()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        await accounts.AddAsync(account);
        var service = new UpdateMyProfileService(accounts);

        var result = await service.UpdateAsync(
            account.Id,
            new UpdateMyProfileCommand(true, null, false, null));

        Assert.Equal(OperationStatus.ValidationFailed, result.Status);
        Assert.Contains("nombreCompleto", result.ValidationErrors.Keys);
        Assert.Equal("Ana López", account.FullName);
        Assert.Equal(0, accounts.UpdateCalls);
    }

    [Theory]
    [InlineData("5512345678")]
    [InlineData("+52 55 1234 5678")]
    [InlineData("+0123456789")]
    public async Task UpdateAsync_TelefonoInvalido_DevuelveValidationFailedYSinEscribir(string phone)
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        account.ChangePhone(PhoneNumber.Create("+525500000000"));
        await accounts.AddAsync(account);
        var service = new UpdateMyProfileService(accounts);

        var result = await service.UpdateAsync(
            account.Id,
            new UpdateMyProfileCommand(false, null, true, phone));

        Assert.Equal(OperationStatus.ValidationFailed, result.Status);
        Assert.Contains("telefono", result.ValidationErrors.Keys);
        Assert.Equal("+525500000000", account.Phone?.Value);
        Assert.Equal(0, accounts.UpdateCalls);
    }

    [Fact]
    public async Task UpdateAsync_TelefonoInvalidoConNombreValido_NoMutaLaCuentaNiEscribe()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        await accounts.AddAsync(account);
        var service = new UpdateMyProfileService(accounts);

        var result = await service.UpdateAsync(
            account.Id,
            new UpdateMyProfileCommand(true, "Ana María López", true, "5512345678"));

        Assert.Equal(OperationStatus.ValidationFailed, result.Status);
        Assert.Contains("telefono", result.ValidationErrors.Keys);
        Assert.Equal("Ana López", account.FullName);
        Assert.Null(account.Phone);
        Assert.Equal(0, accounts.UpdateCalls);
    }

    [Fact]
    public async Task UpdateAsync_ConservaCorreoContrasenaFechaGeneroYUniversidad()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        var universityId = Guid.NewGuid();
        account.SetCurrentUniversity(universityId);
        await accounts.AddAsync(account);
        var service = new UpdateMyProfileService(accounts);
        var originalEmail = account.Email;
        var originalPassword = account.PasswordHash;
        var originalBirthDate = account.BirthDate;
        var originalGender = account.Gender;

        var result = await service.UpdateAsync(
            account.Id,
            new UpdateMyProfileCommand(true, "Ana María López", true, "+525512345678"));

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(originalEmail, account.Email);
        Assert.Equal(originalPassword, account.PasswordHash);
        Assert.Equal(originalBirthDate, account.BirthDate);
        Assert.Equal(originalGender, account.Gender);
        Assert.Equal(universityId, account.CurrentUniversityId);
        Assert.Equal("Ana María López", account.FullName);
        Assert.Equal("+525512345678", account.Phone?.Value);
    }

    [Fact]
    public async Task UpdateAsync_CuentaInexistente_DevuelveNotFound()
    {
        var service = new UpdateMyProfileService(new InMemoryAccountRepository());

        var result = await service.UpdateAsync(
            Guid.NewGuid(),
            new UpdateMyProfileCommand(true, "Nuevo Nombre", false, null));

        Assert.Equal(OperationStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task UpdateAsync_CuentaSuspendida_DevuelveNotFound()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu", status: AccountStatus.Suspended);
        await accounts.AddAsync(account);
        var service = new UpdateMyProfileService(accounts);

        var result = await service.UpdateAsync(
            account.Id,
            new UpdateMyProfileCommand(true, "Nuevo Nombre", false, null));

        Assert.Equal(OperationStatus.NotFound, result.Status);
        Assert.Equal(0, accounts.UpdateCalls);
    }

    [Fact]
    public async Task UpdateAsync_CuentaSinCorreoConfirmado_DevuelveNotFound()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu", emailConfirmed: false);
        await accounts.AddAsync(account);
        var service = new UpdateMyProfileService(accounts);

        var result = await service.UpdateAsync(
            account.Id,
            new UpdateMyProfileCommand(true, "Nuevo Nombre", false, null));

        Assert.Equal(OperationStatus.NotFound, result.Status);
        Assert.Equal(0, accounts.UpdateCalls);
    }

    [Fact]
    public async Task UpdateAsync_ConflictoDeVersion_DevuelveConflict()
    {
        var inner = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        await inner.AddAsync(account);
        var accounts = new ConflictOnUpdateAccountRepository(inner);
        accounts.FailNextUpdate();
        var service = new UpdateMyProfileService(accounts);

        var result = await service.UpdateAsync(
            account.Id,
            new UpdateMyProfileCommand(true, "Nuevo Nombre", false, null));

        Assert.Equal(OperationStatus.Conflict, result.Status);
    }

    [Fact]
    public async Task UpdateAsync_SinCambiosReales_NoEscribeNiIncrementaLaVersion()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        account.ChangePhone(PhoneNumber.Create("+525512345678"));
        await accounts.AddAsync(account);
        var service = new UpdateMyProfileService(accounts);

        var result = await service.UpdateAsync(
            account.Id,
            new UpdateMyProfileCommand(
                HasFullName: true,
                FullName: "  Ana López  ",
                HasPhone: true,
                Phone: " +525512345678 "));

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(0, accounts.UpdateCalls);
        Assert.Equal(1, account.Version);
    }
}
