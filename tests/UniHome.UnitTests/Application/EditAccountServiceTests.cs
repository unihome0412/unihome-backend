using UniHome.Application.Common;
using UniHome.Application.Identity.Admin;
using UniHome.UnitTests.TestSupport;

namespace UniHome.UnitTests.Application;

public sealed class EditAccountServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 10, 0, 0, TimeSpan.Zero);

    private static EditAccountService CreateService(
        InMemoryAccountRepository accounts,
        RecordingVerificationEmailSender? emailSender = null) =>
        new(
            accounts,
            new FixedClock(Now),
            new FixedVerificationCodeGenerator("123456"),
            new Base64VerificationCodeProtector(),
            emailSender ?? new RecordingVerificationEmailSender());

    [Fact]
    public async Task EditAsync_ConDatosValidos_ActualizaNombreYCorreo()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        await accounts.AddAsync(account);
        var service = CreateService(accounts);

        var result = await service.EditAsync(account.Id, "Nuevo Nombre", "nuevo@uni.edu");

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal("Nuevo Nombre", result.Value!.FullName);
        Assert.Equal("nuevo@uni.edu", result.Value.Email.Value);
    }

    [Fact]
    public async Task EditAsync_CuentaInexistente_DevuelveNotFound()
    {
        var service = CreateService(new InMemoryAccountRepository());

        var result = await service.EditAsync(Guid.NewGuid(), "Nombre", "correo@uni.edu");

        Assert.Equal(OperationStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task EditAsync_ConCorreoInvalido_DevuelveValidationFailed()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        await accounts.AddAsync(account);
        var service = CreateService(accounts);

        var result = await service.EditAsync(account.Id, "Nombre", "no-es-un-correo");

        Assert.Equal(OperationStatus.ValidationFailed, result.Status);
        Assert.True(result.ValidationErrors.ContainsKey("correo"));
    }

    [Fact]
    public async Task EditAsync_ConNombreInvalido_DevuelveValidationFailed()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        await accounts.AddAsync(account);
        var service = CreateService(accounts);

        var result = await service.EditAsync(account.Id, " ", "otro@uni.edu");

        Assert.Equal(OperationStatus.ValidationFailed, result.Status);
        Assert.True(result.ValidationErrors.ContainsKey("nombreCompleto"));
    }

    [Fact]
    public async Task EditAsync_ConCorreoYaUsadoPorOtraCuenta_DevuelveValidationFailed()
    {
        var accounts = new InMemoryAccountRepository();
        var existing = AccountTestData.Create("existente@uni.edu");
        await accounts.AddAsync(existing);
        var target = AccountTestData.Create("objetivo@uni.edu");
        await accounts.AddAsync(target);
        var service = CreateService(accounts);

        var result = await service.EditAsync(target.Id, "Nombre", "existente@uni.edu");

        Assert.Equal(OperationStatus.ValidationFailed, result.Status);
        Assert.True(result.ValidationErrors.ContainsKey("correo"));
    }

    [Fact]
    public async Task EditAsync_ConElMismoCorreoPropio_DebePermitirlo()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        await accounts.AddAsync(account);
        var service = CreateService(accounts);

        var result = await service.EditAsync(account.Id, "Nuevo Nombre", "ana@uni.edu");

        Assert.Equal(OperationStatus.Success, result.Status);
    }

    [Fact]
    public async Task EditAsync_ConElMismoCorreoPropio_NoTocaLaConfirmacionExistente()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu", emailConfirmed: true);
        await accounts.AddAsync(account);
        var emailSender = new RecordingVerificationEmailSender();
        var service = CreateService(accounts, emailSender);

        var result = await service.EditAsync(account.Id, "Nuevo Nombre", "ana@uni.edu");

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.True(result.Value!.IsEmailConfirmed);
        Assert.Empty(emailSender.Messages);
    }

    [Fact]
    public async Task EditAsync_CambiaElCorreo_ResetaLaConfirmacionYEnviaUnVerificadorNuevo()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu", emailConfirmed: true);
        await accounts.AddAsync(account);
        var emailSender = new RecordingVerificationEmailSender();
        var service = CreateService(accounts, emailSender);

        var result = await service.EditAsync(account.Id, "Nuevo Nombre", "nuevo@uni.edu");

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.False(result.Value!.IsEmailConfirmed);
        Assert.Null(result.Value.EmailConfirmedAt);
        var message = Assert.Single(emailSender.Messages);
        Assert.Equal("nuevo@uni.edu", message.Email);
    }
}
